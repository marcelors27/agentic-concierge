using System.Collections.Concurrent;
using System.Globalization;
using AgenticConcierge.Worker.Models;
using AgenticConcierge.Worker.Models.Telegram;
using AgenticConcierge.Worker.Services.Messaging;
using AgenticConcierge.Worker.Services.Travelers;

namespace AgenticConcierge.Worker.Services.Onboarding;

public sealed class TelegramOnboardingService
{
    private static readonly CultureInfo BrazilianCulture = new("pt-BR");
    private static readonly string[] SkipTokens = { "pular", "nao tenho", "não tenho", "sem planos", "skip" };

    private readonly ITelegramClient _telegramClient;
    private readonly ITravelerRepository _travelerRepository;
    private readonly ILogger<TelegramOnboardingService> _logger;
    private readonly ConcurrentDictionary<string, TravelerOnboardingSession> _sessions = new(StringComparer.Ordinal);

    public TelegramOnboardingService(
        ITelegramClient telegramClient,
        ITravelerRepository travelerRepository,
        ILogger<TelegramOnboardingService> logger)
    {
        _telegramClient = telegramClient;
        _travelerRepository = travelerRepository;
        _logger = logger;
    }

    public async Task HandleUpdateAsync(TelegramUpdate update, CancellationToken cancellationToken)
    {
        if (update.Message is null)
        {
            _logger.LogDebug("Ignoring update {UpdateId} without message payload.", update.UpdateId);
            return;
        }

        var chatId = update.Message.Chat.Id.ToString(CultureInfo.InvariantCulture);
        var text = update.Message.Text?.Trim();

        if (string.IsNullOrWhiteSpace(text) && update.Message.Contact is null)
        {
            _logger.LogDebug("Ignoring update {UpdateId} from chat {ChatId} without textual content.", update.UpdateId, chatId);
            return;
        }

        if (IsCancelCommand(text))
        {
            if (_sessions.TryRemove(chatId, out _))
            {
                await _telegramClient.SendMessageAsync(chatId, "Cadastro cancelado. Quando quiser retomar, é só dizer oi novamente!", cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                await _telegramClient.SendMessageAsync(chatId, "Não havia nenhum cadastro em andamento, mas estou por aqui se precisar.", cancellationToken)
                    .ConfigureAwait(false);
            }

            return;
        }

        if (IsStartCommand(text))
        {
            _sessions.TryRemove(chatId, out _);
            await StartSessionAsync(chatId, update, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!_sessions.TryGetValue(chatId, out var session))
        {
            await StartSessionAsync(chatId, update, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            await _telegramClient.SendMessageAsync(chatId, "Envie a resposta como texto para que eu possa continuar, por favor.", cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        await ProcessAnswerAsync(session, text, cancellationToken).ConfigureAwait(false);
    }

    private async Task StartSessionAsync(string chatId, TelegramUpdate update, CancellationToken cancellationToken)
    {
        if (await _travelerRepository.TravelerExistsAsync(chatId, cancellationToken).ConfigureAwait(false))
        {
            await _telegramClient.SendMessageAsync(chatId, "Você já está cadastrado e receberá sugestões em breve. Se precisar atualizar algo, avise!", cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var session = CreateSession(chatId, update);
        _sessions[chatId] = session;

        await _telegramClient.SendMessageAsync(chatId, $"Olá {session.DisplayName}! Vou fazer algumas perguntas rápidas para personalizar suas recomendações. (Digite /cancel para interromper.)", cancellationToken)
            .ConfigureAwait(false);
        await _telegramClient.SendMessageAsync(chatId, Prompts.Name, cancellationToken).ConfigureAwait(false);
    }

    private static TravelerOnboardingSession CreateSession(string chatId, TelegramUpdate update)
    {
        var displayName = update.Message?.From?.FirstName
            ?? update.Message?.Chat.FirstName
            ?? update.Message?.Contact?.FirstName
            ?? "viajante";

        return new TravelerOnboardingSession(chatId, displayName);
    }

    private async Task ProcessAnswerAsync(TravelerOnboardingSession session, string text, CancellationToken cancellationToken)
    {
        try
        {
            switch (session.Step)
            {
                case OnboardingStep.Name:
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        await _telegramClient.SendMessageAsync(session.ChatId, "Pode me dizer seu nome completo? :)", cancellationToken).ConfigureAwait(false);
                        return;
                    }

                    session.Name = text.Trim();
                    session.Step = OnboardingStep.HomeCity;
                    await _telegramClient.SendMessageAsync(session.ChatId, "Maravilha! De qual cidade você fala normalmente?", cancellationToken).ConfigureAwait(false);
                    break;

                case OnboardingStep.HomeCity:
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        await _telegramClient.SendMessageAsync(session.ChatId, "Preciso saber sua cidade-base para calibrar as sugestões. Pode informar?", cancellationToken).ConfigureAwait(false);
                        return;
                    }

                    session.HomeCity = text.Trim();
                    session.Step = OnboardingStep.Budget;
                    await _telegramClient.SendMessageAsync(session.ChatId, "Qual orçamento prefere para novas experiências? (econômico, moderado ou premium)", cancellationToken).ConfigureAwait(false);
                    break;

                case OnboardingStep.Budget:
                    var budget = NormalizeBudget(text);
                    if (budget is null)
                    {
                        await _telegramClient.SendMessageAsync(session.ChatId, "Use algo como econômico / moderado / premium (ou descreva em suas palavras).", cancellationToken).ConfigureAwait(false);
                        return;
                    }

                    session.PreferredBudget = budget;
                    session.Step = OnboardingStep.NextTripDestination;
                    await _telegramClient.SendMessageAsync(session.ChatId, "Tem alguma próxima viagem planejada? Se sim, para onde? (digite pular se não tiver planos)", cancellationToken).ConfigureAwait(false);
                    break;

                case OnboardingStep.NextTripDestination:
                    if (ShouldSkip(text))
                    {
                        session.ClearUpcomingTrip();
                        session.Step = OnboardingStep.Interests;
                        await _telegramClient.SendMessageAsync(session.ChatId, Prompts.Interests, cancellationToken).ConfigureAwait(false);
                        return;
                    }

                    session.NextTripDestination = text.Trim();
                    session.Step = OnboardingStep.NextTripStart;
                    await _telegramClient.SendMessageAsync(session.ChatId, "Qual a data de início? (dd/mm/aaaa ou digite pular se ainda não souber)", cancellationToken).ConfigureAwait(false);
                    break;

                case OnboardingStep.NextTripStart:
                    if (ShouldSkip(text))
                    {
                        session.ClearUpcomingTrip();
                        session.Step = OnboardingStep.Interests;
                        await _telegramClient.SendMessageAsync(session.ChatId, Prompts.Interests, cancellationToken).ConfigureAwait(false);
                        return;
                    }

                    if (!TryParseDate(text, out var startDate))
                    {
                        await _telegramClient.SendMessageAsync(session.ChatId, "Não entendi a data. Use o formato dd/mm/aaaa ou digite pular.", cancellationToken).ConfigureAwait(false);
                        return;
                    }

                    session.NextTripStart = startDate;
                    session.Step = OnboardingStep.NextTripEnd;
                    await _telegramClient.SendMessageAsync(session.ChatId, "E quando termina a viagem? (dd/mm/aaaa)", cancellationToken).ConfigureAwait(false);
                    break;

                case OnboardingStep.NextTripEnd:
                    if (ShouldSkip(text))
                    {
                        session.ClearUpcomingTrip();
                        session.Step = OnboardingStep.Interests;
                        await _telegramClient.SendMessageAsync(session.ChatId, Prompts.Interests, cancellationToken).ConfigureAwait(false);
                        return;
                    }

                    if (!TryParseDate(text, out var endDate))
                    {
                        await _telegramClient.SendMessageAsync(session.ChatId, "Não entendi a data final. Use dd/mm/aaaa ou digite pular.", cancellationToken).ConfigureAwait(false);
                        return;
                    }

                    if (session.NextTripStart.HasValue && endDate < session.NextTripStart.Value)
                    {
                        await _telegramClient.SendMessageAsync(session.ChatId, "A data final não pode ser antes do início. Pode revisar?", cancellationToken).ConfigureAwait(false);
                        return;
                    }

                    session.NextTripEnd = endDate;
                    session.Step = OnboardingStep.Interests;
                    await _telegramClient.SendMessageAsync(session.ChatId, Prompts.Interests, cancellationToken).ConfigureAwait(false);
                    break;

                case OnboardingStep.Interests:
                    var interests = ParseList(text);
                    if (interests.Count == 0)
                    {
                        await _telegramClient.SendMessageAsync(session.ChatId, "Liste pelo menos um interesse separado por vírgulas (ex: gastronomia, trilhas).", cancellationToken).ConfigureAwait(false);
                        return;
                    }

                    session.Interests = interests;
                    session.Step = OnboardingStep.Themes;
                    await _telegramClient.SendMessageAsync(session.ChatId, Prompts.Themes, cancellationToken).ConfigureAwait(false);
                    break;

                case OnboardingStep.Themes:
                    session.Themes = ShouldSkip(text)
                        ? new List<string>()
                        : ParseList(text);
                    await PersistTravelerAsync(session, cancellationToken).ConfigureAwait(false);
                    break;

                default:
                    _logger.LogWarning("Unknown onboarding step {Step} for chat {ChatId}. Resetting session.", session.Step, session.ChatId);
                    _sessions.TryRemove(session.ChatId, out _);
                    await _telegramClient.SendMessageAsync(session.ChatId, "Algo não saiu como esperado. Vamos tentar de novo? Envie uma nova mensagem para recomeçar.", cancellationToken).ConfigureAwait(false);
                    break;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to process onboarding answer for chat {ChatId} at step {Step}.", session.ChatId, session.Step);
            await _telegramClient.SendMessageAsync(session.ChatId, "Ops, tive um problema por aqui. Tente novamente em instantes, por favor.", cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task PersistTravelerAsync(TravelerOnboardingSession session, CancellationToken cancellationToken)
    {
        var travelerId = $"trav-{Guid.NewGuid():N}";
        var interests = session.Interests?.Count > 0
            ? session.Interests
            : new List<string> { "descobertas" };
        var themes = session.Themes ?? new List<string>();

        UpcomingTrip? nextTrip = null;
        if (!string.IsNullOrWhiteSpace(session.NextTripDestination) &&
            session.NextTripStart.HasValue &&
            session.NextTripEnd.HasValue)
        {
            nextTrip = new UpcomingTrip(
                session.NextTripDestination!,
                session.NextTripStart.Value,
                session.NextTripEnd.Value,
                themes);
        }

        var traveler = new Traveler(
            travelerId,
            session.Name!,
            session.ChatId,
            new TravelerProfile(session.HomeCity!, interests, session.PreferredBudget ?? "flexível"),
            nextTrip);

        await _travelerRepository.CreateTravelerAsync(traveler, cancellationToken).ConfigureAwait(false);

        if (themes.Count > 0)
        {
            await _travelerRepository.SavePreferredThemesAsync(travelerId, themes, cancellationToken).ConfigureAwait(false);
        }

        _sessions.TryRemove(session.ChatId, out _);
        await _telegramClient.SendMessageAsync(session.ChatId, "Perfeito! Cadastro finalizado. Vou começar a preparar sugestões personalizadas e volto a falar com você em breve.", cancellationToken)
            .ConfigureAwait(false);
    }

    private static bool TryParseDate(string value, out DateTime dateTime)
    {
        if (DateOnly.TryParse(value, BrazilianCulture, DateTimeStyles.None, out var date))
        {
            dateTime = date.ToDateTime(TimeOnly.MinValue);
            return true;
        }

        dateTime = default;
        return false;
    }

    private static string? NormalizeBudget(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var normalized = value.Trim().ToLowerInvariant();
        return normalized switch
        {
            "economico" or "econômico" => "econômico",
            "moderado" => "moderado",
            "premium" => "premium",
            _ => value.Trim()
        };
    }

    private static bool ShouldSkip(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var normalized = value.Trim().ToLowerInvariant();
        return SkipTokens.Contains(normalized);
    }

    private static List<string> ParseList(string value) =>
        value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(v => v.Trim())
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static bool IsCancelCommand(string? value) =>
        value is not null && value.Trim().Equals("/cancel", StringComparison.OrdinalIgnoreCase);

    private static bool IsStartCommand(string? value) =>
        value is not null && value.Trim().Equals("/start", StringComparison.OrdinalIgnoreCase);

    private sealed class TravelerOnboardingSession
    {
        public TravelerOnboardingSession(string chatId, string displayName)
        {
            ChatId = chatId;
            DisplayName = displayName;
        }

        public string ChatId { get; }

        public string DisplayName { get; }

        public OnboardingStep Step { get; set; } = OnboardingStep.Name;

        public string? Name { get; set; }

        public string? HomeCity { get; set; }

        public string? PreferredBudget { get; set; }

        public string? NextTripDestination { get; set; }

        public DateTime? NextTripStart { get; set; }

        public DateTime? NextTripEnd { get; set; }

        public List<string>? Interests { get; set; }

        public List<string>? Themes { get; set; }

        public void ClearUpcomingTrip()
        {
            NextTripDestination = null;
            NextTripStart = null;
            NextTripEnd = null;
        }
    }

    private enum OnboardingStep
    {
        Name,
        HomeCity,
        Budget,
        NextTripDestination,
        NextTripStart,
        NextTripEnd,
        Interests,
        Themes
    }

    private static class Prompts
    {
        public const string Name = "Para começar, qual é o seu nome completo?";
        public const string Interests = "Quais são seus principais interesses de viagem? Separe por vírgulas (ex: gastronomia, trilhas, arte).";
        public const string Themes = "Tem algum tema ou clima preferido para a próxima viagem? (praia, aventura, bem-estar...) Se não tiver, digite pular.";
    }
}
