namespace AgenticConcierge.Worker.Models;

public sealed record Traveler(
    string Id,
    string Name,
    string TelegramChatId,
    TravelerProfile Profile,
    UpcomingTrip? NextTrip);

public sealed record TravelerProfile(
    string HomeCity,
    IReadOnlyCollection<string> Interests,
    string PreferredBudget);

public sealed record UpcomingTrip(
    string Destination,
    DateTime StartDate,
    DateTime EndDate,
    IReadOnlyCollection<string> PreferredThemes);
