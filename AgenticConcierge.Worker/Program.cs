using AgenticConcierge.Worker;
using AgenticConcierge.Worker.Options;
using AgenticConcierge.Worker.Services.Agents;
using AgenticConcierge.Worker.Services.Messaging;
using AgenticConcierge.Worker.Models.Telegram;
using AgenticConcierge.Worker.Services.Onboarding;
using AgenticConcierge.Worker.Services.Rag;
using AgenticConcierge.Worker.Services.Travelers;
using LangChain.Providers;
using LangChain.Providers.OpenAI;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

// Override secret configuration from environment variables when present.
var telegramBotToken = Environment.GetEnvironmentVariable("TELEGRAM_BOT_TOKEN");
if (!string.IsNullOrWhiteSpace(telegramBotToken))
{
    builder.Configuration["Telegram:BotToken"] = telegramBotToken;
}

var openAiApiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
if (!string.IsNullOrWhiteSpace(openAiApiKey))
{
    builder.Configuration["OpenAi:ApiKey"] = openAiApiKey;
}

builder.Services.Configure<SuggestionSchedulerOptions>(builder.Configuration.GetSection("SuggestionScheduler"));
builder.Services.Configure<RagOptions>(builder.Configuration.GetSection("Rag"));
builder.Services.Configure<OpenAiOptions>(builder.Configuration.GetSection("OpenAi"));
builder.Services.Configure<TelegramOptions>(builder.Configuration.GetSection("Telegram"));
builder.Services.Configure<DatabaseOptions>(builder.Configuration.GetSection("Database"));

builder.Services.AddSingleton(provider =>
{
    var options = provider.GetRequiredService<IOptions<OpenAiOptions>>().Value;

    var configuration = new OpenAiConfiguration
    {
        ApiKey = options.ApiKey,
        ChatSettings = new OpenAiChatSettings
        {
            Temperature = options.Temperature
        },
        EmbeddingSettings = new EmbeddingSettings()
    };

    return new OpenAiProvider(configuration);
});

builder.Services.AddSingleton(provider =>
{
    var options = provider.GetRequiredService<IOptions<OpenAiOptions>>().Value;
    var openAiProvider = provider.GetRequiredService<OpenAiProvider>();

    var modelId = string.IsNullOrWhiteSpace(options.Model)
        ? "gpt-4o-mini"
        : options.Model;

    return new OpenAiChatModel(openAiProvider, modelId);
});

builder.Services.AddSingleton(provider =>
{
    var options = provider.GetRequiredService<IOptions<OpenAiOptions>>().Value;
    var openAiProvider = provider.GetRequiredService<OpenAiProvider>();

    var embeddingModel = string.IsNullOrWhiteSpace(options.EmbeddingModel)
        ? "text-embedding-3-large"
        : options.EmbeddingModel;

    return new OpenAiEmbeddingModel(openAiProvider, embeddingModel);
});

builder.Services.AddSingleton<ITravelerRepository, MySqlTravelerRepository>();
builder.Services.AddSingleton<IRagExperienceStore, LangChainExperienceStore>();
builder.Services.AddHttpClient<ITelegramClient, TelegramBotClient>((provider, client) =>
{
    var options = provider.GetRequiredService<IOptions<TelegramOptions>>().Value;
    var apiBase = string.IsNullOrWhiteSpace(options.ApiBaseUrl)
        ? "https://api.telegram.org"
        : options.ApiBaseUrl;

    if (string.IsNullOrWhiteSpace(options.BotToken))
    {
        throw new InvalidOperationException("Telegram BotToken is not configured.");
    }

    client.BaseAddress = new Uri($"{apiBase.TrimEnd('/')}/bot{options.BotToken}/");
});
builder.Services.AddSingleton<ExperienceSuggestionAgent>();
builder.Services.AddSingleton<TelegramOnboardingService>();
builder.Services.AddProblemDetails();
builder.Services.AddHostedService<TelegramWebhookHostedService>();
builder.Services.AddHostedService<Worker>();

var app = builder.Build();
app.MapPost("/telegram/webhook", async Task<IResult> (TelegramUpdate? update, TelegramOnboardingService onboardingService, CancellationToken cancellationToken) =>
{
    if (update is null)
    {
        return Results.BadRequest();
    }

    await onboardingService.HandleUpdateAsync(update, cancellationToken).ConfigureAwait(false);
    return Results.Ok();
});

app.Run();
