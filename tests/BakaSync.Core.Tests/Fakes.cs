using BakaSync.Core.Abstractions;
using BakaSync.Core.Models;

namespace BakaSync.Core.Tests;

internal sealed class ManualTimeProvider : TimeProvider
{
    public DateTimeOffset UtcNow { get; set; } = new(2026, 11, 17, 6, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => UtcNow;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

internal sealed class FakeAccountStore : IAccountStore
{
    private readonly Dictionary<string, Account> _accounts = new(StringComparer.Ordinal);
    private string? _activeId;

    public Task<Account?> GetAsync(string accountId, CancellationToken cancellationToken)
        => Task.FromResult(_accounts.GetValueOrDefault(accountId));

    public Task<Account?> GetActiveAsync(CancellationToken cancellationToken)
        => Task.FromResult(_activeId is null ? null : _accounts.GetValueOrDefault(_activeId));

    public Task SaveAsync(Account account, bool makeActive, CancellationToken cancellationToken)
    {
        _accounts[account.Id] = account;
        if (makeActive)
        {
            _activeId = account.Id;
        }

        return Task.CompletedTask;
    }

    public Task DeleteAsync(string accountId, CancellationToken cancellationToken)
    {
        _accounts.Remove(accountId);
        if (_activeId == accountId)
        {
            _activeId = null;
        }

        return Task.CompletedTask;
    }
}

internal sealed class FakeTokenStore : ITokenStore
{
    public Dictionary<string, TokenSet> Tokens { get; } = new(StringComparer.Ordinal);

    public Task<TokenSet?> GetAsync(string accountId, CancellationToken cancellationToken)
        => Task.FromResult(Tokens.GetValueOrDefault(accountId));

    public Task SaveAsync(string accountId, TokenSet tokens, CancellationToken cancellationToken)
    {
        Tokens[accountId] = tokens;
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string accountId, CancellationToken cancellationToken)
    {
        Tokens.Remove(accountId);
        return Task.CompletedTask;
    }
}

internal sealed class FakeBakalariClient : IBakalariClient
{
    public Func<Uri, string, string, CancellationToken, Task<BakalariLoginResult>>? LoginHandler { get; set; }
    public Func<Uri, string, CancellationToken, Task<BakalariLoginResult>>? RefreshHandler { get; set; }
    public Func<Uri, string, CancellationToken, Task<BakalariUser>>? UserHandler { get; set; }

    public Func<Uri, string, DateOnly, DateOnly, CancellationToken, Task<TimetableSnapshot>>? TimetableHandler
    {
        get;
        set;
    }

    public Func<Uri, string, CancellationToken, Task<TimetableSnapshot>>? PermanentHandler { get; set; }

    public Func<Uri, string, DateOnly, CancellationToken, Task<IReadOnlyList<Substitution>>>? SubstitutionsHandler
    {
        get;
        set;
    }

    public Func<Uri, string, DateOnly, CancellationToken, Task<IReadOnlyList<SchoolEvent>>>? MyEventsHandler
    {
        get;
        set;
    }

    public int RefreshCalls { get; private set; }
    public int TimetableCalls { get; private set; }
    public int MyEventsCalls { get; private set; }
    public List<string> UsedAccessTokens { get; } = [];

    public Task<BakalariLoginResult> LoginAsync(Uri schoolBaseUrl, string username, string password,
        CancellationToken cancellationToken)
        => LoginHandler?.Invoke(schoolBaseUrl, username, password, cancellationToken)
           ?? throw new NotSupportedException("LoginHandler is not configured.");

    public Task<BakalariLoginResult> RefreshAsync(Uri schoolBaseUrl, string refreshToken,
        CancellationToken cancellationToken)
    {
        RefreshCalls++;
        return RefreshHandler?.Invoke(schoolBaseUrl, refreshToken, cancellationToken)
               ?? throw new NotSupportedException("RefreshHandler is not configured.");
    }

    public Task<BakalariUser> GetUserAsync(Uri schoolBaseUrl, string accessToken, CancellationToken cancellationToken)
        => UserHandler?.Invoke(schoolBaseUrl, accessToken, cancellationToken)
           ?? throw new NotSupportedException("UserHandler is not configured.");

    public Task<TimetableSnapshot> GetTimetableAsync(
        Uri schoolBaseUrl,
        string accessToken,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        TimetableCalls++;
        UsedAccessTokens.Add(accessToken);
        return TimetableHandler?.Invoke(schoolBaseUrl, accessToken, from, to, cancellationToken)
               ?? throw new NotSupportedException("TimetableHandler is not configured.");
    }

    public Task<TimetableSnapshot> GetPermanentTimetableAsync(
        Uri schoolBaseUrl,
        string accessToken,
        CancellationToken cancellationToken)
        => PermanentHandler?.Invoke(schoolBaseUrl, accessToken, cancellationToken)
           ?? Task.FromResult(new TimetableSnapshot());

    public Task<IReadOnlyList<Substitution>> GetSubstitutionsAsync(
        Uri schoolBaseUrl,
        string accessToken,
        DateOnly from,
        CancellationToken cancellationToken)
        => SubstitutionsHandler?.Invoke(schoolBaseUrl, accessToken, from, cancellationToken)
           ?? Task.FromResult<IReadOnlyList<Substitution>>([]);

    public Task<IReadOnlyList<SchoolEvent>> GetMyEventsAsync(
        Uri schoolBaseUrl,
        string accessToken,
        DateOnly from,
        CancellationToken cancellationToken)
    {
        MyEventsCalls++;
        UsedAccessTokens.Add(accessToken);
        return MyEventsHandler?.Invoke(schoolBaseUrl, accessToken, from, cancellationToken)
               ?? Task.FromResult<IReadOnlyList<SchoolEvent>>([]);
    }
}

internal sealed class InMemoryLessonRepository : ILessonRepository
{
    private readonly Dictionary<string, Lesson> _lessons = new(StringComparer.Ordinal);

    public Task<IReadOnlyList<Lesson>> GetRangeAsync(
        string accountId,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        var result = _lessons.Values
            .Where(l => l.AccountId == accountId && l.Date >= from && l.Date <= to)
            .OrderBy(l => l.Date)
            .ThenBy(l => l.PeriodNumber)
            .ToArray();
        return Task.FromResult<IReadOnlyList<Lesson>>(result);
    }

    public Task<SyncDiff> ApplySnapshotAsync(
        string accountId,
        DateOnly from,
        DateOnly to,
        IReadOnlyList<Lesson> lessons,
        CancellationToken cancellationToken)
    {
        var existing = _lessons.Values
            .Where(l => l.AccountId == accountId && l.Date >= from && l.Date <= to)
            .ToDictionary(l => l.LessonKey, StringComparer.Ordinal);

        var added = 0;
        var updated = 0;
        var unchanged = 0;
        var keys = new HashSet<string>(StringComparer.Ordinal);

        foreach (var lesson in lessons)
        {
            keys.Add(lesson.LessonKey);
            if (!existing.TryGetValue(lesson.LessonKey, out var current))
            {
                added++;
            }
            else if (current.RevisionHash != lesson.RevisionHash)
            {
                updated++;
            }
            else
            {
                unchanged++;
            }

            _lessons[$"{accountId}|{lesson.LessonKey}"] = lesson;
        }

        var removed = 0;
        foreach (var current in existing.Values)
        {
            if (!keys.Contains(current.LessonKey))
            {
                _lessons.Remove($"{accountId}|{current.LessonKey}");
                removed++;
            }
        }

        return Task.FromResult(new SyncDiff
        {
            Added = added,
            Updated = updated,
            Removed = removed,
            Unchanged = unchanged
        });
    }
}

internal sealed class InMemorySchoolEventRepository : ISchoolEventRepository
{
    private readonly Dictionary<string, SchoolEvent> _events = new(StringComparer.Ordinal);

    public Task<IReadOnlyList<SchoolEvent>> GetRangeAsync(
        string accountId,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        var result = _events
            .Where(pair => pair.Key.StartsWith($"{accountId}|", StringComparison.Ordinal))
            .Select(pair => pair.Value)
            .Where(schoolEvent => schoolEvent.Overlaps(from, to))
            .ToArray();
        return Task.FromResult<IReadOnlyList<SchoolEvent>>(result);
    }

    public Task ApplySnapshotAsync(
        string accountId,
        DateOnly from,
        DateOnly to,
        IReadOnlyList<SchoolEvent> events,
        DateTimeOffset retrievedAtUtc,
        CancellationToken cancellationToken)
    {
        var current = events
            .Where(schoolEvent => schoolEvent.Overlaps(from, to))
            .ToDictionary(schoolEvent => schoolEvent.Id, StringComparer.Ordinal);

        foreach (var key in _events
                     .Where(pair => pair.Key.StartsWith($"{accountId}|", StringComparison.Ordinal))
                     .Where(pair => pair.Value.Overlaps(from, to))
                     .Where(pair => !current.ContainsKey(pair.Value.Id))
                     .Select(pair => pair.Key)
                     .ToArray())
        {
            _events.Remove(key);
        }

        foreach (var schoolEvent in current.Values)
        {
            _events[$"{accountId}|{schoolEvent.Id}"] = schoolEvent;
        }

        return Task.CompletedTask;
    }
}

internal sealed class InMemoryCalendarMappingStore : ICalendarMappingStore
{
    public Dictionary<string, CalendarMapping> Mappings { get; } = new(StringComparer.Ordinal);

    public Task<IReadOnlyList<CalendarMapping>> GetForAccountAsync(string accountId,
        CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<CalendarMapping>>(
            [.. Mappings.Values.Where(m => m.AccountId == accountId)]);

    public Task SaveAsync(CalendarMapping mapping, CancellationToken cancellationToken)
    {
        Mappings[mapping.MappingKey] = mapping;
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string accountId, string mappingKey, CancellationToken cancellationToken)
    {
        Mappings.Remove(mappingKey);
        return Task.CompletedTask;
    }

    public Task DeleteForAccountAsync(string accountId, CancellationToken cancellationToken)
    {
        foreach (var key in Mappings.Values.Where(m => m.AccountId == accountId).Select(m => m.MappingKey).ToArray())
        {
            Mappings.Remove(key);
        }

        return Task.CompletedTask;
    }
}

internal sealed class InMemorySyncRunStore : ISyncRunStore
{
    public List<SyncRun> Runs { get; } = [];

    public Task RecordAsync(SyncRun run, CancellationToken cancellationToken)
    {
        Runs.Add(run);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<SyncRun>> GetRecentAsync(string accountId, int limit, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<SyncRun>>(
            [.. Runs.Where(r => r.AccountId == accountId).TakeLast(limit).Reverse()]);
}

internal sealed class InMemorySettingsStore : ISettingsStore
{
    public AppSettings Settings { get; set; } = new();

    public Task<AppSettings> GetAsync(CancellationToken cancellationToken) => Task.FromResult(Settings);

    public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        Settings = settings;
        return Task.CompletedTask;
    }
}

internal sealed class FakeCalendarService : ICalendarService
{
    private int _nextId;

    public CalendarPermission Permission { get; set; } = CalendarPermission.Authorized;
    public CalendarPermission? PermissionAfterRequest { get; set; }
    public int RequestAccessCalls { get; private set; }
    public bool FailUpserts { get; set; }
    public bool FailDeletes { get; set; }
    public List<CalendarEvent> Upserts { get; } = [];
    public List<string> Deletes { get; } = [];
    public List<CalendarInfo> Calendars { get; } = [new("cal-1", "BakaSync", "iCloud", true)];

    public Task<CalendarPermission> RequestAccessAsync(CancellationToken cancellationToken)
    {
        RequestAccessCalls++;
        if (PermissionAfterRequest is not null)
        {
            Permission = PermissionAfterRequest.Value;
        }

        return Task.FromResult(Permission);
    }

    public Task<CalendarPermission> GetPermissionAsync(CancellationToken cancellationToken)
        => Task.FromResult(Permission);

    public Task<IReadOnlyList<CalendarInfo>> GetCalendarsAsync(CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<CalendarInfo>>(Calendars);

    public Task<CalendarWriteResult> UpsertEventAsync(
        CalendarEvent calendarEvent,
        string? existingEventId,
        CancellationToken cancellationToken)
    {
        if (FailUpserts)
        {
            throw new InvalidOperationException("The calendar rejected the write.");
        }

        Upserts.Add(calendarEvent);
        var id = existingEventId ?? $"evt-{++_nextId}";
        return Task.FromResult(new CalendarWriteResult(id, calendarEvent.CalendarId ?? "cal-1"));
    }

    public Task DeleteEventAsync(string eventId, CancellationToken cancellationToken)
    {
        if (FailDeletes)
        {
            throw new InvalidOperationException("The calendar rejected the delete.");
        }

        Deletes.Add(eventId);
        return Task.CompletedTask;
    }
}

internal sealed class FakeBackgroundScheduler : IBackgroundSyncScheduler
{
    public bool Initialized { get; private set; }
    public TimeSpan? ScheduledInterval { get; private set; }
    public int CancelCount { get; private set; }

    public Task InitializeAsync(CancellationToken cancellationToken)
    {
        Initialized = true;
        return Task.CompletedTask;
    }

    public Task ScheduleAsync(TimeSpan interval, CancellationToken cancellationToken)
    {
        ScheduledInterval = interval;
        return Task.CompletedTask;
    }

    public Task CancelAsync(CancellationToken cancellationToken)
    {
        CancelCount++;
        return Task.CompletedTask;
    }
}

internal static class TestData
{
    public static Account Account(string id = "acct-1") => new()
    {
        Id = id,
        SchoolBaseUrl = new Uri("https://school.example/bakalari/"),
        UserId = "user-1",
        DisplayName = "Test Student",
        ClassName = "X.A",
        SchoolName = "Test School",
        CreatedAtUtc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
    };

    public static TokenSet ValidTokens(DateTimeOffset now) => new()
    {
        AccessToken = "access-valid",
        RefreshToken = "refresh-valid",
        ExpiresAtUtc = now.AddHours(1)
    };

    public static SchoolEvent SchoolEvent(
        DateOnly date,
        string id = "event-1",
        string title = "School event",
        bool wholeDay = false,
        TimeSpan? offset = null)
    {
        var utcOffset = offset ?? TimeSpan.FromHours(1);
        var startsAt = wholeDay
            ? new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), utcOffset)
            : new DateTimeOffset(date.ToDateTime(new TimeOnly(8, 0)), utcOffset);
        var endsAt = wholeDay
            ? new DateTimeOffset(date.ToDateTime(new TimeOnly(23, 59)), utcOffset)
            : startsAt.AddHours(2);

        return new SchoolEvent
        {
            Id = id,
            Title = title,
            Description = "Event description",
            Times =
            [
                new SchoolEventTime
                {
                    WholeDay = wholeDay,
                    StartsAt = startsAt,
                    EndsAt = endsAt
                }
            ],
            EventType = new SchoolEventType
            {
                Id = "SA",
                Abbrev = "škol",
                Name = "školní akce"
            },
            Rooms =
            [
                new SchoolEventEntity
                {
                    Id = "SR",
                    Abbrev = "1a",
                    Name = "Room 1a"
                }
            ]
        };
    }

    public static TimetableSnapshot Snapshot(
        DateOnly date,
        TimeSpan offset,
        bool canceled = false,
        string subjectAbbrev = "M",
        string room = "101")
    {
        return new TimetableSnapshot
        {
            RetrievedAtUtc = DateTimeOffset.UtcNow,
            Hours =
            [
                new TimetableHour { Id = 3, Caption = "1", BeginTime = "8:00", EndTime = "8:45" },
                new TimetableHour { Id = 4, Caption = "2", BeginTime = "8:55", EndTime = "9:40" }
            ],
            Days =
            [
                new TimetableDay
                {
                    Date = date,
                    UtcOffset = offset,
                    DayOfWeek = 2,
                    DayType = "WorkDay",
                    Atoms =
                    [
                        new TimetableAtom
                        {
                            HourId = 3,
                            SubjectId = "10",
                            SubjectName = "Matematika",
                            SubjectAbbrev = subjectAbbrev,
                            TeacherId = "U1",
                            TeacherName = "Novák Jan",
                            TeacherAbbrev = "No",
                            RoomId = "R1",
                            RoomName = "Room 101",
                            RoomAbbrev = room,
                            GroupIds = ["G1"],
                            GroupName = "X.A",
                            Change = canceled
                                ? new TimetableChange { ChangeType = "Canceled", Description = "Absence" }
                                : null
                        },
                        new TimetableAtom
                        {
                            HourId = 4,
                            SubjectId = "11",
                            SubjectName = "Fyzika",
                            SubjectAbbrev = "F",
                            TeacherId = "U2",
                            TeacherName = "Dvořák Petr",
                            TeacherAbbrev = "Dv",
                            RoomId = "R2",
                            RoomName = "Room 202",
                            RoomAbbrev = "202",
                            GroupIds = ["G1"],
                            GroupName = "X.A"
                        }
                    ]
                }
            ]
        };
    }
}
