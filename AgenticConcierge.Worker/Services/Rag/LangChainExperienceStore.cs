using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AgenticConcierge.Worker.Models;
using AgenticConcierge.Worker.Options;
using LangChain.Providers;
using LangChain.Providers.OpenAI;
using Microsoft.Extensions.Options;

namespace AgenticConcierge.Worker.Services.Rag;

public sealed class LangChainExperienceStore : IRagExperienceStore
{
    private readonly OpenAiEmbeddingModel _embeddingModel;
    private readonly RagOptions _options;
    private readonly ILogger<LangChainExperienceStore> _logger;
    private readonly IHostEnvironment _environment;

    private readonly List<EmbeddedExperience> _cache = [];
    private bool _embeddingsAvailable;

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public LangChainExperienceStore(
        OpenAiEmbeddingModel embeddingModel,
        IOptions<RagOptions> options,
        IHostEnvironment environment,
        ILogger<LangChainExperienceStore> logger)
    {
        _embeddingModel = embeddingModel;
        _options = options.Value;
        _environment = environment;
        _logger = logger;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        if (_cache.Count > 0)
        {
            return;
        }

        var dataPath = ResolveDataPath(_options.DataPath);

        if (!File.Exists(dataPath))
        {
            _logger.LogWarning("Experience seed file not found at {Path}.", dataPath);
            return;
        }

        await using var stream = File.OpenRead(dataPath);
        var seeds = await JsonSerializer.DeserializeAsync<List<ExperienceSeed>>(stream, SerializerOptions, cancellationToken)
                    ?? [];

        var embeddingsGenerated = false;

        foreach (var seed in seeds)
        {
            var experience = MapToDomain(seed);
            if (experience is null)
            {
                continue;
            }

            var vector = await EmbedAsync(experience.Description, cancellationToken, $"experience {experience.Id}");

            _cache.Add(new EmbeddedExperience(experience, vector));
            embeddingsGenerated = vector.Length > 0 || embeddingsGenerated;
        }

        _embeddingsAvailable = embeddingsGenerated;
        _logger.LogInformation("Loaded {Count} experiences into vector store.", _cache.Count);
    }

    public async Task<IReadOnlyList<TravelExperience>> GetRelevantExperiencesAsync(
        Traveler traveler,
        CancellationToken cancellationToken)
    {
        if (_cache.Count == 0)
        {
            await InitializeAsync(cancellationToken);
        }

        if (_cache.Count == 0)
        {
            return Array.Empty<TravelExperience>();
        }

        var query = BuildQuery(traveler);
        var queryEmbedding = await EmbedAsync(query, cancellationToken, "traveler query");

        var ranked = _cache
            .Select(sample =>
            {
                var score = sample.Embedding.Length == 0
                    ? 0
                    : CosineSimilarity(queryEmbedding, sample.Embedding);

                return new
                {
                    sample.Experience,
                    Score = score
                };
            })
            .Where(sample => sample.Score >= _options.SimilarityThreshold)
            .OrderByDescending(sample => sample.Score)
            .Take(_options.TopK)
            .Select(sample => sample.Experience)
            .ToList();

        if (_embeddingsAvailable && ranked.Count > 0)
        {
            return ranked;
        }

        return FallbackByTags(traveler);
    }

    private string ResolveDataPath(string configuredPath)
        => Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.Combine(_environment.ContentRootPath, configuredPath);

    private static TravelExperience? MapToDomain(ExperienceSeed seed)
    {
        if (seed.Id is null || seed.Destination is null)
        {
            return null;
        }

        return new TravelExperience(
            seed.Id,
            seed.Destination,
            seed.Title ?? seed.Destination,
            seed.Description ?? string.Empty,
            seed.Tags ?? Array.Empty<string>(),
            seed.EstimatedCost);
    }

    private static string BuildQuery(Traveler traveler)
    {
        var interests = string.Join(", ", traveler.Profile.Interests);
        var themes = traveler.NextTrip is null
            ? string.Empty
            : string.Join(", ", traveler.NextTrip.PreferredThemes);

        return $"Experiências em {traveler.NextTrip?.Destination ?? traveler.Profile.HomeCity} para viajante com interesses em {interests}. Temas preferidos: {themes}.";
    }

    private static double CosineSimilarity(IReadOnlyList<float> left, IReadOnlyList<float> right)
    {
        var length = Math.Min(left.Count, right.Count);
        double dot = 0;
        double leftMagnitude = 0;
        double rightMagnitude = 0;

        for (var i = 0; i < length; i++)
        {
            dot += left[i] * right[i];
            leftMagnitude += left[i] * left[i];
            rightMagnitude += right[i] * right[i];
        }

        if (leftMagnitude == 0 || rightMagnitude == 0)
        {
            return 0;
        }

        return dot / (Math.Sqrt(leftMagnitude) * Math.Sqrt(rightMagnitude));
    }

    private sealed record ExperienceSeed(
        string? Id,
        string? Destination,
        string? Title,
        string? Description,
        IReadOnlyCollection<string>? Tags,
        decimal EstimatedCost);

    private sealed record EmbeddedExperience(TravelExperience Experience, float[] Embedding);

    private IReadOnlyList<TravelExperience> FallbackByTags(Traveler traveler)
    {
        var preferredThemes = traveler.NextTrip?.PreferredThemes ?? Array.Empty<string>();
        var interests = traveler.Profile.Interests;

        var ranked = _cache
            .Select(sample => new
            {
                sample.Experience,
                Score = ScoreByOverlap(sample.Experience.Tags, preferredThemes, interests)
            })
            .OrderByDescending(sample => sample.Score)
            .Take(_options.TopK)
            .Select(sample => sample.Experience)
            .ToList();

        return ranked;
    }

    private static double ScoreByOverlap(
        IReadOnlyCollection<string> tags,
        IReadOnlyCollection<string> themes,
        IReadOnlyCollection<string> interests)
    {
        static double ComputeOverlap(IReadOnlyCollection<string> left, IReadOnlyCollection<string> right)
        {
            if (left.Count == 0 || right.Count == 0)
            {
                return 0;
            }

            var leftSet = new HashSet<string>(left, StringComparer.OrdinalIgnoreCase);
            leftSet.IntersectWith(right);
            return leftSet.Count / (double)Math.Max(1, right.Count);
        }

        return (ComputeOverlap(tags, themes) * 0.6) + (ComputeOverlap(tags, interests) * 0.4);
    }

    private async Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken, string? context = null)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Array.Empty<float>();
        }

        var request = new EmbeddingRequest
        {
            Strings = new List<string> { text }
        };

        try
        {
            var response = await _embeddingModel.CreateEmbeddingsAsync(request, new EmbeddingSettings(), cancellationToken);
            return response.Values.Length > 0
                ? response.Values[0]
                : Array.Empty<float>();
        }
        catch (Exception ex)
        {
            if (!string.IsNullOrWhiteSpace(context))
            {
                _logger.LogError(ex, "Failed to create embedding for {Context}.", context);
            }
            else
            {
                _logger.LogError(ex, "Failed to create embedding for text snippet.");
            }

            return Array.Empty<float>();
        }
    }
}
