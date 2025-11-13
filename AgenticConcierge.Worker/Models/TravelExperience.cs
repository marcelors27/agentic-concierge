namespace AgenticConcierge.Worker.Models;

public sealed record TravelExperience(
    string Id,
    string Destination,
    string Title,
    string Description,
    IReadOnlyCollection<string> Tags,
    decimal EstimatedCost);
