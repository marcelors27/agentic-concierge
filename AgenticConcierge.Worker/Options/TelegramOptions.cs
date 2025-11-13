namespace AgenticConcierge.Worker.Options;

public sealed class TelegramOptions
{
    public string BotName { get; set; } = "TripEvolved Concierge";

    public string BotUsername { get; set; } = "@tripevolved_bot";

    public string BotToken { get; set; } = string.Empty;

    public string ApiBaseUrl { get; set; } = "https://api.telegram.org";

    public bool ConfigureWebhookOnStart { get; set; }

    public string? WebhookUrl { get; set; }
}
