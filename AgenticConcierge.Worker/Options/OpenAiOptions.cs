namespace AgenticConcierge.Worker.Options;

public sealed class OpenAiOptions
{
    public string ApiKey { get; set; } = string.Empty;

    public string? Model { get; set; }
        = "gpt-4o-mini";

    public double Temperature { get; set; } = 0.2;

    public string EmbeddingModel { get; set; } = "text-embedding-3-large";
}
