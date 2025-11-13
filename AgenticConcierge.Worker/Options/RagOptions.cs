namespace AgenticConcierge.Worker.Options;

public sealed class RagOptions
{
    public int TopK { get; set; } = 5;

    public double SimilarityThreshold { get; set; } = 0.6;

    public string DataPath { get; set; } = "Data/experiences.json";
}
