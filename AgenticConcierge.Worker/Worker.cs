using AgenticConcierge.Worker.Models;
using AgenticConcierge.Worker.Options;
using AgenticConcierge.Worker.Services.Agents;
using AgenticConcierge.Worker.Services.Messaging;
using AgenticConcierge.Worker.Services.Rag;
using AgenticConcierge.Worker.Services.Travelers;
using Microsoft.Extensions.Options;

namespace AgenticConcierge.Worker;

public class Worker : BackgroundService
{
    private readonly ITravelerRepository _travelerRepository;
    private readonly IRagExperienceStore _experienceStore;
    private readonly ExperienceSuggestionAgent _agent;
    private readonly ITelegramClient _telegramClient;
    private readonly SuggestionSchedulerOptions _options;
    private readonly ILogger<Worker> _logger;

    public Worker(
        ITravelerRepository travelerRepository,
        IRagExperienceStore experienceStore,
        ExperienceSuggestionAgent agent,
        ITelegramClient telegramClient,
        IOptions<SuggestionSchedulerOptions> options,
        ILogger<Worker> logger)
    {
        _travelerRepository = travelerRepository;
        _experienceStore = experienceStore;
        _agent = agent;
        _telegramClient = telegramClient;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            _logger.LogWarning("Suggestion worker is disabled via configuration.");
            await Task.Delay(Timeout.Infinite, stoppingToken).ConfigureAwait(false);
            return;
        }

        await _experienceStore.InitializeAsync(stoppingToken).ConfigureAwait(false);

        var interval = TimeSpan.FromMinutes(Math.Max(1, _options.IntervalMinutes));
        _logger.LogInformation("Starting suggestion loop with interval {Interval}.", interval);

        await RunIterationAsync(stoppingToken).ConfigureAwait(false);

        using var timer = new PeriodicTimer(interval);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            await RunIterationAsync(stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task RunIterationAsync(CancellationToken cancellationToken)
    {
        try
        {
            var travelers = await _travelerRepository.GetActiveTravelersAsync(cancellationToken).ConfigureAwait(false);
            if (travelers.Count == 0)
            {
                _logger.LogInformation("No active travelers found for suggestion run.");
                return;
            }

            foreach (var traveler in travelers)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var experiences = await _experienceStore.GetRelevantExperiencesAsync(traveler, cancellationToken).ConfigureAwait(false);
                var message = await _agent.CreateSuggestionMessageAsync(traveler, experiences, cancellationToken).ConfigureAwait(false);
                await _telegramClient.SendMessageAsync(traveler.TelegramChatId, message, cancellationToken).ConfigureAwait(false);

                _logger.LogInformation("Suggestion sent to traveler {TravelerId} with {ExperienceCount} experiences.", traveler.Id, experiences.Count);
            }
        }
        catch (OperationCanceledException)
        {
            // Graceful shutdown.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during suggestion iteration.");
        }
    }
}
