using AgenticConcierge.Worker.Options;
using Microsoft.Extensions.Options;

namespace AgenticConcierge.Worker.Services.Messaging;

public sealed class TelegramWebhookHostedService : IHostedService
{
    private readonly ITelegramClient _telegramClient;
    private readonly TelegramOptions _options;
    private readonly ILogger<TelegramWebhookHostedService> _logger;

    public TelegramWebhookHostedService(
        ITelegramClient telegramClient,
        IOptions<TelegramOptions> options,
        ILogger<TelegramWebhookHostedService> logger)
    {
        _telegramClient = telegramClient;
        _logger = logger;
        _options = options.Value;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_options.ConfigureWebhookOnStart)
        {
            _logger.LogInformation("Telegram webhook auto-configuration disabled.");
            return;
        }

        if (string.IsNullOrWhiteSpace(_options.WebhookUrl))
        {
            throw new InvalidOperationException("Telegram webhook URL is not configured but webhook auto-configuration is enabled.");
        }

        try
        {
            await _telegramClient.ConfigureWebhookAsync(_options.WebhookUrl, cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("Telegram webhook configured for URL {WebhookUrl}.", _options.WebhookUrl);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to configure Telegram webhook.");
            throw;
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
