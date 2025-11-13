namespace AgenticConcierge.Worker.Options;

public sealed class SuggestionSchedulerOptions
{
    public bool Enabled { get; set; } = true;

    public int IntervalMinutes { get; set; } = 120;
}
