using BakaSync.Core.Models;
using BakaSync.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BakaSync.Core.Tests;

public sealed class SqliteStoreTests
{
    private static readonly DateOnly Date = new(2026, 11, 17);
    private static readonly DateTimeOffset Seen = new(2026, 11, 17, 6, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AccountsRoundTripAndOnlyOneIsActive()
    {
        using var temp = new TempDatabase();
        var store = new SqliteAccountStore(temp.Database);
        var first = TestData.Account("first");
        var second = TestData.Account("second");

        await store.SaveAsync(first, makeActive: true, CancellationToken.None);
        await store.SaveAsync(second, makeActive: false, CancellationToken.None);

        Assert.Equal("first", (await store.GetActiveAsync(CancellationToken.None))!.Id);
        Assert.Equal("second", (await store.GetAsync("second", CancellationToken.None))!.Id);

        await store.SaveAsync(second, makeActive: true, CancellationToken.None);
        Assert.Equal("second", (await store.GetActiveAsync(CancellationToken.None))!.Id);

        await store.DeleteAsync("second", CancellationToken.None);
        Assert.Null(await store.GetAsync("second", CancellationToken.None));
        Assert.Null(await store.GetActiveAsync(CancellationToken.None));
    }

    [Fact]
    public async Task SettingsRoundTripAndAreClamped()
    {
        using var temp = new TempDatabase();
        var store = new SqliteSettingsStore(temp.Database);

        await store.SaveAsync(new AppSettings
        {
            SyncPastDays = 500,
            SyncFutureDays = -4,
            BackgroundIntervalMinutes = 1,
            CalendarSyncEnabled = true,
            CalendarId = "cal-9",
            CalendarName = "School",
            IncludeCanceledInCalendar = false
        }, CancellationToken.None);

        var stored = await store.GetAsync(CancellationToken.None);

        Assert.Equal(60, stored.SyncPastDays);
        Assert.Equal(1, stored.SyncFutureDays);
        Assert.Equal(15, stored.BackgroundIntervalMinutes);
        Assert.True(stored.CalendarSyncEnabled);
        Assert.Equal("cal-9", stored.CalendarId);
        Assert.Equal("School", stored.CalendarName);
        Assert.False(stored.IncludeCanceledInCalendar);
    }

    [Fact]
    public async Task SettingsReturnDefaultsWhenNothingIsStored()
    {
        using var temp = new TempDatabase();

        var stored = await new SqliteSettingsStore(temp.Database).GetAsync(CancellationToken.None);

        Assert.Equal(new AppSettings(), stored);
    }

    [Fact]
    public async Task LessonRepositoryDetectsAddedUpdatedRemovedAndUnchangedLessons()
    {
        using var temp = new TempDatabase();
        var repository = new SqliteLessonRepository(temp.Database);

        var first = await repository.ApplySnapshotAsync(
            "acct-1",
            Date,
            Date,
            [Lesson("one", "h1"), Lesson("two", "h2", period: 2)],
            CancellationToken.None);

        Assert.Equal(2, first.Added);
        Assert.Equal(0, first.Updated);
        Assert.Equal(0, first.Removed);

        var second = await repository.ApplySnapshotAsync(
            "acct-1",
            Date,
            Date,
            [Lesson("one", "h1b"), Lesson("three", "h3", period: 3)],
            CancellationToken.None);

        Assert.Equal(1, second.Added);
        Assert.Equal(1, second.Updated);
        Assert.Equal(1, second.Removed);
        Assert.Equal(0, second.Unchanged);

        var stored = await repository.GetRangeAsync("acct-1", Date, Date, CancellationToken.None);
        Assert.Equal(2, stored.Count);
        Assert.Contains(stored, l => l is { LessonKey: "one", RevisionHash: "h1b" });
        Assert.Contains(stored, l => l.LessonKey == "three");

        var third = await repository.ApplySnapshotAsync(
            "acct-1",
            Date,
            Date,
            stored,
            CancellationToken.None);

        Assert.Equal(0, third.Added);
        Assert.Equal(0, third.Updated);
        Assert.Equal(0, third.Removed);
        Assert.Equal(2, third.Unchanged);
    }

    [Fact]
    public async Task LessonRangeQueryIsScopedToAccountAndDates()
    {
        using var temp = new TempDatabase();
        var repository = new SqliteLessonRepository(temp.Database);

        await repository.ApplySnapshotAsync(
            "acct-1",
            Date.AddDays(-1),
            Date.AddDays(2),
            [
                Lesson("before", "h", date: Date.AddDays(-1)),
                Lesson("inside", "h", date: Date),
                Lesson("after", "h", date: Date.AddDays(2))
            ],
            CancellationToken.None);

        await repository.ApplySnapshotAsync(
            "acct-2",
            Date,
            Date,
            [Lesson("other", "h")],
            CancellationToken.None);

        var range = await repository.GetRangeAsync("acct-1", Date, Date.AddDays(1), CancellationToken.None);

        var lesson = Assert.Single(range);
        Assert.Equal("inside", lesson.LessonKey);
        Assert.Equal("Matematika", lesson.Subject);
        Assert.Equal(1, lesson.PeriodNumber);
        Assert.Equal(new DateTimeOffset(2026, 11, 17, 8, 0, 0, TimeSpan.FromHours(1)), lesson.StartsAt);
        Assert.Equal(Seen, lesson.LastSeenAtUtc);
    }

    [Fact]
    public async Task SchoolEventRepositoryCachesAndFiltersEventsByDate()
    {
        using var temp = new TempDatabase();
        var repository = new SqliteSchoolEventRepository(temp.Database);
        var first = TestData.SchoolEvent(Date, id: "first", title: "School trip");
        var later = TestData.SchoolEvent(Date.AddDays(10), id: "later", title: "Later event");

        await repository.ApplySnapshotAsync(
            "acct-1",
            Date.AddDays(-30),
            Date.AddDays(30),
            [first, later],
            Seen,
            CancellationToken.None);

        var cached = Assert.Single(await repository.GetRangeAsync(
            "acct-1", Date, Date, CancellationToken.None));
        Assert.Equal("School trip", cached.Title);
        Assert.Equal("Event description", cached.Description);
        Assert.Equal("školní akce", cached.TypeLabel);
        Assert.Equal("1a", cached.Location);
        Assert.Equal(TimeSpan.FromHours(1), cached.Times[0].StartsAt.Offset);
        Assert.Empty(await repository.GetRangeAsync("acct-2", Date, Date, CancellationToken.None));
    }

    [Fact]
    public async Task SchoolEventRepositoryIgnoresEntriesWithoutValidTimes()
    {
        using var temp = new TempDatabase();
        var repository = new SqliteSchoolEventRepository(temp.Database);
        var noTimes = new SchoolEvent
        {
            Id = "not-schedulable",
            Title = "Missing times",
            Times = []
        };

        await repository.ApplySnapshotAsync(
            "acct-1",
            Date,
            Date,
            [noTimes],
            Seen,
            CancellationToken.None);

        Assert.Empty(await repository.GetRangeAsync(
            "acct-1", Date, Date, CancellationToken.None));
    }

    [Fact]
    public async Task SchoolEventSnapshotReplacesStaleEventsInTheRange()
    {
        using var temp = new TempDatabase();
        var repository = new SqliteSchoolEventRepository(temp.Database);

        await repository.ApplySnapshotAsync(
            "acct-1",
            Date,
            Date,
            [TestData.SchoolEvent(Date, id: "old", title: "Old event")],
            Seen,
            CancellationToken.None);
        await repository.ApplySnapshotAsync(
            "acct-1",
            Date,
            Date,
            [TestData.SchoolEvent(Date, id: "new", title: "New event")],
            Seen,
            CancellationToken.None);

        var cached = Assert.Single(await repository.GetRangeAsync(
            "acct-1", Date, Date, CancellationToken.None));
        Assert.Equal("new", cached.Id);
        Assert.Equal("New event", cached.Title);
    }

    [Fact]
    public async Task CalendarMappingsCanBeSavedReadAndDeleted()
    {
        using var temp = new TempDatabase();
        var store = new SqliteCalendarMappingStore(temp.Database);
        var mapping = new CalendarMapping
        {
            AccountId = "acct-1",
            MappingKey = "bakasync:v1:acct-1:one",
            EventId = "evt-1",
            CalendarId = "cal-1",
            ContentHash = "hash-1",
            UpdatedAtUtc = Seen
        };

        await store.SaveAsync(mapping, CancellationToken.None);
        await store.SaveAsync(mapping with { ContentHash = "hash-2" }, CancellationToken.None);

        var stored = Assert.Single(await store.GetForAccountAsync("acct-1", CancellationToken.None));
        Assert.Equal("evt-1", stored.EventId);
        Assert.Equal("hash-2", stored.ContentHash);

        await store.DeleteAsync("acct-1", mapping.MappingKey, CancellationToken.None);
        Assert.Empty(await store.GetForAccountAsync("acct-1", CancellationToken.None));
    }

    [Fact]
    public async Task SyncRunsAreReturnedNewestFirst()
    {
        using var temp = new TempDatabase();
        var store = new SqliteSyncRunStore(temp.Database);

        for (var i = 0; i < 3; i++)
        {
            await store.RecordAsync(new SyncRun
            {
                AccountId = "acct-1",
                Trigger = SyncTrigger.Background,
                Outcome = SyncOutcome.Success,
                LessonsAdded = i,
                StartedAtUtc = Seen.AddMinutes(i),
                CompletedAtUtc = Seen.AddMinutes(i).AddSeconds(1),
                DurationMs = 1000 + i
            }, CancellationToken.None);
        }

        var recent = await store.GetRecentAsync("acct-1", 2, CancellationToken.None);

        Assert.Equal(2, recent.Count);
        Assert.Equal(2, recent[0].LessonsAdded);
        Assert.Equal(1, recent[1].LessonsAdded);
    }

    [Fact]
    public async Task DeletingAnAccountRemovesOwnedData()
    {
        using var temp = new TempDatabase();
        var accounts = new SqliteAccountStore(temp.Database);
        var lessons = new SqliteLessonRepository(temp.Database);
        var events = new SqliteSchoolEventRepository(temp.Database);
        var mappings = new SqliteCalendarMappingStore(temp.Database);
        var runs = new SqliteSyncRunStore(temp.Database);

        await accounts.SaveAsync(TestData.Account(), makeActive: true, CancellationToken.None);
        await lessons.ApplySnapshotAsync("acct-1", Date, Date, [Lesson("one", "h")], CancellationToken.None);
        await events.ApplySnapshotAsync(
            "acct-1",
            Date,
            Date,
            [TestData.SchoolEvent(Date)],
            Seen,
            CancellationToken.None);
        await mappings.SaveAsync(new CalendarMapping
        {
            AccountId = "acct-1",
            MappingKey = "key",
            EventId = "evt",
            ContentHash = "hash",
            UpdatedAtUtc = Seen
        }, CancellationToken.None);
        await runs.RecordAsync(new SyncRun
        {
            AccountId = "acct-1",
            Trigger = SyncTrigger.Manual,
            Outcome = SyncOutcome.Success,
            StartedAtUtc = Seen,
            CompletedAtUtc = Seen,
            DurationMs = 1
        }, CancellationToken.None);

        await accounts.DeleteAsync("acct-1", CancellationToken.None);

        Assert.Empty(await lessons.GetRangeAsync("acct-1", Date, Date, CancellationToken.None));
        Assert.Empty(await events.GetRangeAsync("acct-1", Date, Date, CancellationToken.None));
        Assert.Empty(await mappings.GetForAccountAsync("acct-1", CancellationToken.None));
        Assert.Empty(await runs.GetRecentAsync("acct-1", 10, CancellationToken.None));
    }

    private static Lesson Lesson(
        string key,
        string hash,
        int period = 1,
        DateOnly? date = null)
    {
        var day = date ?? Date;
        var startsAt = new DateTimeOffset(
            day.ToDateTime(new TimeOnly(7 + period, 0)),
            TimeSpan.FromHours(1));

        return new Lesson
        {
            AccountId = "acct-1",
            LessonKey = key,
            Date = day,
            HourId = 2 + period,
            PeriodNumber = period,
            StartsAt = startsAt,
            EndsAt = startsAt.AddMinutes(45),
            Subject = "Matematika",
            SubjectAbbrev = "M",
            Teacher = "Novák Jan",
            TeacherAbbrev = "No",
            Room = "Room 101",
            RoomAbbrev = "101",
            Group = "X.A",
            ChangeType = LessonChangeType.None,
            RevisionHash = hash,
            LastSeenAtUtc = Seen
        };
    }

    private sealed class TempDatabase : IDisposable
    {
        public TempDatabase()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                $"bakasync-tests-{Guid.NewGuid():N}.db");
            Database = new SqliteDatabase(Path);
            Database.Initialize();
        }

        private string Path { get; }

        public SqliteDatabase Database { get; }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                try
                {
                    File.Delete(Path + suffix);
                }
                catch (IOException)
                {
                    // Best effort cleanup for the test temp files.
                }
            }
        }
    }
}
