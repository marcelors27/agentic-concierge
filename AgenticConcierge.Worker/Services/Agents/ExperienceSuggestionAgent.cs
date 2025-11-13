using System.Linq;
using System.Text;
using AgenticConcierge.Worker.Models;
using AgenticConcierge.Worker.Options;
using LangChain.Providers;
using LangChain.Providers.OpenAI;
using Microsoft.Extensions.Options;

namespace AgenticConcierge.Worker.Services.Agents;

public sealed class ExperienceSuggestionAgent
{
    private readonly OpenAiChatModel _chatModel;
    private readonly OpenAiChatSettings _chatSettings;
    private readonly ILogger<ExperienceSuggestionAgent> _logger;

    public ExperienceSuggestionAgent(
        OpenAiChatModel chatModel,
        IOptions<OpenAiOptions> options,
        ILogger<ExperienceSuggestionAgent> logger)
    {
        _chatModel = chatModel;
        _logger = logger;

        var openAiOptions = options.Value;
        _chatSettings = new OpenAiChatSettings
        {
            Temperature = openAiOptions.Temperature
        };
    }

    public async Task<string> CreateSuggestionMessageAsync(
        Traveler traveler,
        IReadOnlyList<TravelExperience> experiences,
        CancellationToken cancellationToken)
    {
        if (experiences.Count == 0)
        {
            return $"Olá {traveler.Name}! Assim que encontrarmos algo que combine com seus interesses avisaremos por aqui. Conte se quiser explorar algum tema específico.";
        }

        var prompt = BuildPrompt(traveler, experiences);

        try
        {
            var request = new ChatRequest
            {
                Messages = new[]
                {
                    new Message(prompt.SystemPrompt, MessageRole.System, string.Empty),
                    new Message(prompt.UserPrompt, MessageRole.Human, string.Empty)
                }
            };

            var response = await _chatModel.GenerateAsync(request, _chatSettings, cancellationToken);
            var text = response.LastMessageContent;

            return string.IsNullOrWhiteSpace(text)
                ? prompt.FallbackMessage
                : text.Trim();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to generate suggestion message for traveler {TravelerId}", traveler.Id);
            return prompt.FallbackMessage;
        }
    }

    private static SuggestionPrompt BuildPrompt(Traveler traveler, IReadOnlyList<TravelExperience> experiences)
    {
        var systemPrompt = string.Join(Environment.NewLine, new[]
        {
            "Você é um concierge de viagens altamente personalizado.",
            "Escreva uma mensagem curta para Telegram com tom caloroso e propositivo.",
            "Traga no máximo três experiências recomendadas e destaque por que elas combinam com o viajante.",
            "Finalize convidando o viajante a compartilhar preferências ou ajustes."
        });

        var topExperiences = experiences.Take(3).ToList();

        var userPromptBuilder = new StringBuilder();
        userPromptBuilder.AppendLine("Contexto do viajante e experiências:");
        userPromptBuilder.AppendLine($"Nome: {traveler.Name}");
        userPromptBuilder.AppendLine($"Cidade base: {traveler.Profile.HomeCity}");
        userPromptBuilder.AppendLine($"Orçamento preferido: {traveler.Profile.PreferredBudget}");
        userPromptBuilder.AppendLine($"Interesses: {string.Join(", ", traveler.Profile.Interests)}");

        if (traveler.NextTrip is not null)
        {
            userPromptBuilder.AppendLine($"Próxima viagem: {traveler.NextTrip.Destination} | {traveler.NextTrip.StartDate:dd/MM} - {traveler.NextTrip.EndDate:dd/MM}");
            userPromptBuilder.AppendLine($"Temas desejados: {string.Join(", ", traveler.NextTrip.PreferredThemes)}");
        }

        userPromptBuilder.AppendLine();
        userPromptBuilder.AppendLine("Sugestões:");

        foreach (var experience in topExperiences)
        {
            userPromptBuilder.AppendLine($"- {experience.Title} em {experience.Destination} (≈ {experience.EstimatedCost:C0})");
            userPromptBuilder.AppendLine($"  Descrição: {experience.Description}");
            userPromptBuilder.AppendLine($"  Tags: {string.Join(", ", experience.Tags)}");
        }

        userPromptBuilder.AppendLine();
        userPromptBuilder.Append("Com base nisso, escreva a mensagem final agora.");

        var fallback = new StringBuilder()
            .AppendLine($"Olá {traveler.Name}! Encontrei experiências que podem combinar com você:")
            .AppendLine(string.Join(Environment.NewLine, topExperiences.Select(e => $"• {e.Title} em {e.Destination} ({e.EstimatedCost:C0})")))
            .Append("Me conte se alguma faz sentido ou se quer algo diferente.")
            .ToString();

        return new SuggestionPrompt(systemPrompt, userPromptBuilder.ToString(), fallback);
    }

    private sealed record SuggestionPrompt(string SystemPrompt, string UserPrompt, string FallbackMessage);
}
