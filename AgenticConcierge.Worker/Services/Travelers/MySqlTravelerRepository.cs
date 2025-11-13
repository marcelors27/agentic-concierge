using AgenticConcierge.Worker.Models;
using AgenticConcierge.Worker.Options;
using Dapper;
using Microsoft.Extensions.Options;
using MySqlConnector;

namespace AgenticConcierge.Worker.Services.Travelers;

public sealed class MySqlTravelerRepository : ITravelerRepository
{
    private readonly string _connectionString;
    private readonly ILogger<MySqlTravelerRepository> _logger;

    private const string TravelersSql = """
SELECT
    t.id,
    t.name,
    t.telegram_chat_id AS TelegramChatId,
    t.home_city AS HomeCity,
    t.preferred_budget AS PreferredBudget,
    t.next_trip_destination AS NextTripDestination,
    t.next_trip_start AS NextTripStart,
    t.next_trip_end AS NextTripEnd
FROM travelers t
WHERE t.is_active = 1;
""";

    private const string InterestsSql = """
SELECT traveler_id AS TravelerId, interest
FROM traveler_interests;
""";

    private const string ThemesSql = """
SELECT traveler_id AS TravelerId, theme
FROM traveler_trip_themes;
""";

    private const string TravelerExistsSql = """
SELECT COUNT(1)
FROM travelers
WHERE telegram_chat_id = @ChatId;
""";

    private const string InsertTravelerSql = """
INSERT INTO travelers (
    id,
    name,
    telegram_chat_id,
    home_city,
    preferred_budget,
    next_trip_destination,
    next_trip_start,
    next_trip_end,
    is_active)
VALUES (
    @Id,
    @Name,
    @TelegramChatId,
    @HomeCity,
    @PreferredBudget,
    @NextTripDestination,
    @NextTripStart,
    @NextTripEnd,
    1);
""";

    private const string InsertInterestSql = """
INSERT INTO traveler_interests (traveler_id, interest)
VALUES (@TravelerId, @Interest)
ON DUPLICATE KEY UPDATE interest = VALUES(interest);
""";

    private const string InsertThemeSql = """
INSERT INTO traveler_trip_themes (traveler_id, theme)
VALUES (@TravelerId, @Theme)
ON DUPLICATE KEY UPDATE theme = VALUES(theme);
""";

    public MySqlTravelerRepository(
        IOptions<DatabaseOptions> options,
        ILogger<MySqlTravelerRepository> logger)
    {
        _connectionString = options.Value.ConnectionString;
        _logger = logger;
    }

    public async Task<IReadOnlyList<Traveler>> GetActiveTravelersAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException("Database connection string is not configured.");
        }

        await using var connection = new MySqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        var travelerRows = (await connection.QueryAsync<TravelerRow>(new CommandDefinition(
            TravelersSql,
            cancellationToken: cancellationToken))).ToList();

        if (travelerRows.Count == 0)
        {
            _logger.LogWarning("No travelers returned from database.");
            return Array.Empty<Traveler>();
        }

        var interestsLookup = await LoadLookupAsync(connection, InterestsSql, cancellationToken).ConfigureAwait(false);
        var themesLookup = await LoadLookupAsync(connection, ThemesSql, cancellationToken).ConfigureAwait(false);

        var travelers = travelerRows
            .Select(row =>
            {
                var interests = interestsLookup.TryGetValue(row.Id, out var travelerInterests)
                    ? travelerInterests
                    : Array.Empty<string>();

                var themes = themesLookup.TryGetValue(row.Id, out var travelerThemes)
                    ? travelerThemes
                    : Array.Empty<string>();

                var profile = new TravelerProfile(
                    row.HomeCity ?? "Cidade não informada",
                    interests,
                    row.PreferredBudget ?? "flexível");

                UpcomingTrip? upcomingTrip = null;
                if (!string.IsNullOrWhiteSpace(row.NextTripDestination) &&
                    row.NextTripStart.HasValue &&
                    row.NextTripEnd.HasValue)
                {
                    upcomingTrip = new UpcomingTrip(
                        row.NextTripDestination,
                        row.NextTripStart.Value,
                        row.NextTripEnd.Value,
                        themes);
                }

                return new Traveler(
                    row.Id,
                    row.Name,
                    row.TelegramChatId,
                    profile,
                    upcomingTrip);
            })
            .ToList();

        return travelers;
    }

    public async Task<bool> TravelerExistsAsync(string telegramChatId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException("Database connection string is not configured.");
        }

        await using var connection = new MySqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        var count = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            TravelerExistsSql,
            new { ChatId = telegramChatId },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return count > 0;
    }

    public async Task CreateTravelerAsync(Traveler traveler, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException("Database connection string is not configured.");
        }

        await using var connection = new MySqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var upcomingTrip = traveler.NextTrip;
        await connection.ExecuteAsync(new CommandDefinition(
            InsertTravelerSql,
            new
            {
                traveler.Id,
                traveler.Name,
                traveler.TelegramChatId,
                HomeCity = traveler.Profile.HomeCity,
                PreferredBudget = traveler.Profile.PreferredBudget,
                NextTripDestination = upcomingTrip?.Destination,
                NextTripStart = upcomingTrip?.StartDate,
                NextTripEnd = upcomingTrip?.EndDate
            },
            transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        if (traveler.Profile.Interests.Count > 0)
        {
            var interestRows = traveler.Profile.Interests
                .Where(interest => !string.IsNullOrWhiteSpace(interest))
                .Select(interest => new { TravelerId = traveler.Id, Interest = interest.Trim() })
                .DistinctBy(row => row.Interest, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (interestRows.Length > 0)
            {
                await connection.ExecuteAsync(new CommandDefinition(
                    InsertInterestSql,
                    interestRows,
                    transaction,
                    cancellationToken: cancellationToken)).ConfigureAwait(false);
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Traveler {TravelerId} ({Name}) stored in database.", traveler.Id, traveler.Name);
    }

    public async Task SavePreferredThemesAsync(string travelerId, IReadOnlyCollection<string> themes, CancellationToken cancellationToken)
    {
        if (themes.Count == 0)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException("Database connection string is not configured.");
        }

        var rows = themes
            .Where(theme => !string.IsNullOrWhiteSpace(theme))
            .Select(theme => new { TravelerId = travelerId, Theme = theme.Trim() })
            .DistinctBy(row => row.Theme, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (rows.Length == 0)
        {
            return;
        }

        await using var connection = new MySqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await connection.ExecuteAsync(new CommandDefinition(
            InsertThemeSql,
            rows,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private static async Task<Dictionary<string, IReadOnlyCollection<string>>> LoadLookupAsync(
        MySqlConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        var rows = await connection.QueryAsync<LookupRow>(new CommandDefinition(sql, cancellationToken: cancellationToken))
            .ConfigureAwait(false);

        return rows
            .GroupBy(row => row.TravelerId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyCollection<string>)group
                    .Select(row => row.Value)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList());
    }

    private sealed record TravelerRow(
        string Id,
        string Name,
        string TelegramChatId,
        string? HomeCity,
        string? PreferredBudget,
        string? NextTripDestination,
        DateTime? NextTripStart,
        DateTime? NextTripEnd);

    private sealed record LookupRow(string TravelerId, string Value);
}
