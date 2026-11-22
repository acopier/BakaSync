using BakaSync.Core.Models;

namespace BakaSync.Core.Abstractions;

public interface IBakalariClient
{
    Task<BakalariLoginResult> LoginAsync(
        Uri schoolBaseUrl,
        string username,
        string password,
        CancellationToken cancellationToken);

    Task<BakalariLoginResult> RefreshAsync(
        Uri schoolBaseUrl,
        string refreshToken,
        CancellationToken cancellationToken);

    Task<BakalariUser> GetUserAsync(
        Uri schoolBaseUrl,
        string accessToken,
        CancellationToken cancellationToken);

    /// <summary>Fetches the "actual" timetable week by week and filters it to the range.</summary>
    Task<TimetableSnapshot> GetTimetableAsync(
        Uri schoolBaseUrl,
        string accessToken,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken);

    /// <summary>Fetches the permanent timetable for the current week (best effort).</summary>
    Task<TimetableSnapshot> GetPermanentTimetableAsync(
        Uri schoolBaseUrl,
        string accessToken,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<Substitution>> GetSubstitutionsAsync(
        Uri schoolBaseUrl,
        string accessToken,
        DateOnly from,
        CancellationToken cancellationToken);

    /// <summary>Fetches the signed-in user's events from the supplied date onward.</summary>
    Task<IReadOnlyList<SchoolEvent>> GetMyEventsAsync(
        Uri schoolBaseUrl,
        string accessToken,
        DateOnly from,
        CancellationToken cancellationToken);
}

public interface ITokenStore
{
    Task<TokenSet?> GetAsync(string accountId, CancellationToken cancellationToken);
    Task SaveAsync(string accountId, TokenSet tokens, CancellationToken cancellationToken);
    Task DeleteAsync(string accountId, CancellationToken cancellationToken);
}

public interface IAccountStore
{
    Task<Account?> GetAsync(string accountId, CancellationToken cancellationToken);
    Task<Account?> GetActiveAsync(CancellationToken cancellationToken);
    Task SaveAsync(Account account, bool makeActive, CancellationToken cancellationToken);
    Task DeleteAsync(string accountId, CancellationToken cancellationToken);
}

public interface ILessonRepository
{
    Task<IReadOnlyList<Lesson>> GetRangeAsync(
        string accountId,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the stored lessons in the requested range inside a single
    /// transaction and returns the detected changes.
    /// </summary>
    Task<SyncDiff> ApplySnapshotAsync(
        string accountId,
        DateOnly from,
        DateOnly to,
        IReadOnlyList<Lesson> lessons,
        CancellationToken cancellationToken);
}

public interface ISchoolEventRepository
{
    Task<IReadOnlyList<SchoolEvent>> GetRangeAsync(
        string accountId,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the cached events that overlap the requested range. Events are
    /// supplied by the "My Events" endpoint and are not calendar-mapped.
    /// </summary>
    Task ApplySnapshotAsync(
        string accountId,
        DateOnly from,
        DateOnly to,
        IReadOnlyList<SchoolEvent> events,
        DateTimeOffset retrievedAtUtc,
        CancellationToken cancellationToken);
}

public interface ICalendarMappingStore
{
    Task<IReadOnlyList<CalendarMapping>> GetForAccountAsync(string accountId, CancellationToken cancellationToken);
    Task SaveAsync(CalendarMapping mapping, CancellationToken cancellationToken);
    Task DeleteAsync(string accountId, string mappingKey, CancellationToken cancellationToken);
    Task DeleteForAccountAsync(string accountId, CancellationToken cancellationToken);
}

public interface ISyncRunStore
{
    Task RecordAsync(SyncRun run, CancellationToken cancellationToken);
    Task<IReadOnlyList<SyncRun>> GetRecentAsync(string accountId, int limit, CancellationToken cancellationToken);
}

public interface ISettingsStore
{
    Task<AppSettings> GetAsync(CancellationToken cancellationToken);
    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken);
}
