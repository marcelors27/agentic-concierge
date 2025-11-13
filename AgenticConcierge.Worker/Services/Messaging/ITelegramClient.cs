namespace AgenticConcierge.Worker.Services.Messaging;

public interface ITelegramClient
{
    Task SendMessageAsync(string chatId, string message, CancellationToken cancellationToken);

    Task SendMessageAsync(string chatId, string message, string? parseMode, CancellationToken cancellationToken);

    Task ConfigureWebhookAsync(string webhookUrl, CancellationToken cancellationToken);
}
