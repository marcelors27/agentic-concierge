using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AgenticConcierge.Worker.Options;
using Microsoft.Extensions.Options;

namespace AgenticConcierge.Worker.Services.Messaging;

public sealed class TelegramBotClient : ITelegramClient
{
    private const string SendMessageEndpoint = "sendMessage";
    private const string SetWebhookEndpoint = "setWebhook";

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly HttpClient _httpClient;
    private readonly ILogger<TelegramBotClient> _logger;
    private readonly TelegramOptions _options;

    public TelegramBotClient(
        HttpClient httpClient,
        IOptions<TelegramOptions> options,
        ILogger<TelegramBotClient> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
        _options = options.Value;

        if (string.IsNullOrWhiteSpace(_options.BotToken))
        {
            throw new InvalidOperationException("Telegram bot token must be configured before sending messages.");
        }
    }

    public Task SendMessageAsync(string chatId, string message, CancellationToken cancellationToken) =>
        SendMessageAsync(chatId, message, parseMode: null, cancellationToken);

    public async Task SendMessageAsync(string chatId, string message, string? parseMode, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(chatId))
        {
            throw new ArgumentException("Chat id must be provided.", nameof(chatId));
        }

        if (string.IsNullOrWhiteSpace(message))
        {
            throw new ArgumentException("Message must be provided.", nameof(message));
        }

        var request = new SendMessageRequest(chatId, message, parseMode, DisableWebPagePreview: true);
        var response = await _httpClient.PostAsJsonAsync(SendMessageEndpoint, request, SerializerOptions, cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            _logger.LogError(
                "Telegram API sendMessage failed for chat {ChatId}. StatusCode={StatusCode}. Body={Body}",
                chatId,
                response.StatusCode,
                body);

            response.EnsureSuccessStatusCode();
        }
    }

    private sealed record SendMessageRequest(
        [property: JsonPropertyName("chat_id")] string ChatId,
        [property: JsonPropertyName("text")] string Text,
        [property: JsonPropertyName("parse_mode")] string? ParseMode,
        [property: JsonPropertyName("disable_web_page_preview")] bool DisableWebPagePreview);

    public async Task ConfigureWebhookAsync(string webhookUrl, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(webhookUrl))
        {
            throw new ArgumentException("Webhook URL must be provided.", nameof(webhookUrl));
        }

        var payload = new SetWebhookRequest(webhookUrl.Trim());
        var response = await _httpClient.PostAsJsonAsync(SetWebhookEndpoint, payload, SerializerOptions, cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            _logger.LogError("Telegram API setWebhook failed. StatusCode={StatusCode}. Body={Body}", response.StatusCode, body);
            response.EnsureSuccessStatusCode();
        }
    }

    private sealed record SetWebhookRequest([property: JsonPropertyName("url")] string Url);
}
