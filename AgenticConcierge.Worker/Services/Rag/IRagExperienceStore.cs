using AgenticConcierge.Worker.Models;

namespace AgenticConcierge.Worker.Services.Rag;

public interface IRagExperienceStore
{
    Task InitializeAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<TravelExperience>> GetRelevantExperiencesAsync(
        Traveler traveler,
        CancellationToken cancellationToken);
}
