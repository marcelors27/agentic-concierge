using AgenticConcierge.Worker.Models;

namespace AgenticConcierge.Worker.Services.Travelers;

public interface ITravelerRepository
{
    Task<IReadOnlyList<Traveler>> GetActiveTravelersAsync(CancellationToken cancellationToken);

    Task<bool> TravelerExistsAsync(string telegramChatId, CancellationToken cancellationToken);

    Task CreateTravelerAsync(Traveler traveler, CancellationToken cancellationToken);

    Task SavePreferredThemesAsync(string travelerId, IReadOnlyCollection<string> themes, CancellationToken cancellationToken);
}
