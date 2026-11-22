using BakaSync.Core.Models;
using BakaSync.Core.Sync;
using Microsoft.Extensions.Logging.Abstractions;

namespace BakaSync.Core.Tests;

public sealed class TimetableSyncServiceTests
{
    private static readonly DateOnly Date = new(2026, 11, 17);

    [Fact]
    public async Task FirstSyncStoresLessonsAndRecordsARun()
    {
        var harness = new Harness
        {
            Client =
            {
                TimetableHandler = (_, _, _, _, _) =>
                    Task.FromResult(TestData.Snapshot(Date, TimeSpan.FromHours(1)))
            }
        };

        var result = await harness.Sync.SyncAsync(SyncTrigger.Manual, CancellationToken.None);

        Assert.Equal(SyncOutcome.Success, result.Outcome);
        Assert.Equal(2, result.LessonsAdded);
        Assert.Equal(2, (await harness.Lessons.GetRangeAsync(
            harness.Account.Id, Date, Date, CancellationToken.None)).Count);
        Assert.Single(harness.Runs.Runs);
        Assert.Equal(SyncTrigger.Manual, harness.Runs.Runs[0].Trigger);
    }

    [Fact]
    public async Task SecondSyncIsIdempotent()
    {
        var harness = new Harness
        {
            Client =
            {
                TimetableHandler = (_, _, _, _, _) =>
                    Task.FromResult(TestData.Snapshot(Date, TimeSpan.FromHours(1)))
            }
        };

        await harness.Sync.SyncAsync(SyncTrigger.Manual, CancellationToken.None);
        var second = await harness.Sync.SyncAsync(SyncTrigger.Background, CancellationToken.None);

        Assert.Equal(SyncOutcome.Success, second.Outcome);
        Assert.Equal(0, second.LessonsAdded);
        Assert.Equal(0, second.LessonsUpdated);
        Assert.Equal(0, second.LessonsRemoved);
        Assert.Equal(2, (await harness.Lessons.GetRangeAsync(
            harness.Account.Id, Date, Date, CancellationToken.None)).Count);
    }

    [Fact]
    public async Task SkipsWhenNoAccountIsSignedIn()
    {
        var harness = new Harness();
        await harness.Accounts.DeleteAsync(harness.Account.Id, CancellationToken.None);

        var result = await harness.Sync.SyncAsync(SyncTrigger.Background, CancellationToken.None);

        Assert.Equal(SyncOutcome.Skipped, result.Outcome);
        Assert.Empty(harness.Client.UsedAccessTokens);
    }

    [Fact]
    public async Task ReportsAuthenticationFailureAndKeepsStoredLessons()
    {
        var harness = new Harness
        {
            Client =
            {
                TimetableHandler = (_, _, _, _, _) =>
                    Task.FromResult(TestData.Snapshot(Date, TimeSpan.FromHours(1)))
            }
        };
        await harness.Sync.SyncAsync(SyncTrigger.Manual, CancellationToken.None);

        harness.Client.TimetableHandler = (_, _, _, _, _) =>
            throw new BakalariAuthenticationException("The session expired.");
        harness.Client.RefreshHandler = (_, _, _) => Task.FromResult(new BakalariLoginResult
        {
            AccessToken = "refreshed",
            RefreshToken = "refresh-2",
            ExpiresIn = TimeSpan.FromHours(1)
        });

        var result = await harness.Sync.SyncAsync(SyncTrigger.Background, CancellationToken.None);

        Assert.Equal(SyncOutcome.AuthenticationFailure, result.Outcome);
        Assert.Equal(2, (await harness.Lessons.GetRangeAsync(
            harness.Account.Id, Date, Date, CancellationToken.None)).Count);
        Assert.Equal(SyncOutcome.AuthenticationFailure, harness.Runs.Runs[^1].Outcome);
    }

    [Fact]
    public async Task ClassifiesNetworkFailuresAsRetryable()
    {
        var harness = new Harness
        {
            Client =
            {
                TimetableHandler = (_, _, _, _, _) =>
                    throw new BakalariNetworkException("offline", new HttpRequestException("offline"))
            }
        };

        var result = await harness.Sync.SyncAsync(SyncTrigger.Background, CancellationToken.None);

        Assert.Equal(SyncOutcome.RetryableFailure, result.Outcome);
    }

    [Fact]
    public async Task ClassifiesClientErrorsAsPermanent()
    {
        var harness = new Harness
        {
            Client =
            {
                TimetableHandler = (_, _, _, _, _) =>
                    throw new BakalariApiException("bad request", 400)
            }
        };

        var result = await harness.Sync.SyncAsync(SyncTrigger.Background, CancellationToken.None);

        Assert.Equal(SyncOutcome.PermanentFailure, result.Outcome);
    }

    [Fact]
    public async Task SynchronizesCalendarEventsWhenEnabled()
    {
        var harness = new Harness
        {
            Settings =
            {
                Settings = new AppSettings
                {
                    CalendarSyncEnabled = true,
                    CalendarId = "cal-1"
                }
            },
            Client =
            {
                TimetableHandler = (_, _, _, _, _) =>
                    Task.FromResult(TestData.Snapshot(Date, TimeSpan.FromHours(1)))
            }
        };

        var result = await harness.Sync.SyncAsync(SyncTrigger.Manual, CancellationToken.None);

        Assert.Equal(SyncOutcome.Success, result.Outcome);
        Assert.Equal(2, result.CalendarAdded);
        Assert.Equal(2, harness.Calendar.Upserts.Count);
        Assert.Equal(2, harness.Mappings.Mappings.Count);
    }

    [Fact]
    public async Task RemovesCalendarEventsForLessonsThatDisappear()
    {
        var harness = new Harness
        {
            Settings =
            {
                Settings = new AppSettings
                {
                    CalendarSyncEnabled = true,
                    CalendarId = "cal-1"
                }
            }
        };
        var full = TestData.Snapshot(Date, TimeSpan.FromHours(1));
        harness.Client.TimetableHandler = (_, _, _, _, _) => Task.FromResult(full);

        await harness.Sync.SyncAsync(SyncTrigger.Manual, CancellationToken.None);

        var day = full.Days[0];
        var trimmed = full with
        {
            Days = [day with { Atoms = [day.Atoms[0]] }]
        };
        harness.Client.TimetableHandler = (_, _, _, _, _) => Task.FromResult(trimmed);

        var result = await harness.Sync.SyncAsync(SyncTrigger.Manual, CancellationToken.None);

        Assert.Equal(1, result.CalendarRemoved);
        Assert.Single(harness.Calendar.Deletes);
        Assert.Single(harness.Mappings.Mappings);
        Assert.Single(await harness.Lessons.GetRangeAsync(
            harness.Account.Id, Date, Date, CancellationToken.None));
    }

    [Fact]
    public async Task CalendarPermissionDenialProducesAPartialSuccess()
    {
        var harness = new Harness
        {
            Settings =
            {
                Settings = new AppSettings
                {
                    CalendarSyncEnabled = true,
                    CalendarId = "cal-1"
                }
            },
            Calendar =
            {
                Permission = CalendarPermission.Denied
            },
            Client =
            {
                TimetableHandler = (_, _, _, _, _) =>
                    Task.FromResult(TestData.Snapshot(Date, TimeSpan.FromHours(1)))
            }
        };

        var result = await harness.Sync.SyncAsync(SyncTrigger.Manual, CancellationToken.None);

        Assert.Equal(SyncOutcome.PartialSuccess, result.Outcome);
        Assert.Contains("Calendar", result.Message);
        Assert.Empty(harness.Calendar.Upserts);
    }

    [Fact]
    public async Task PermanentTimetableFailureDoesNotFailTheSync()
    {
        var harness = new Harness
        {
            Client =
            {
                TimetableHandler = (_, _, _, _, _) =>
                    Task.FromResult(TestData.Snapshot(Date, TimeSpan.FromHours(1))),
                PermanentHandler = (_, _, _) =>
                    throw new BakalariApiException("not supported", 404)
            }
        };

        var result = await harness.Sync.SyncAsync(SyncTrigger.Manual, CancellationToken.None);

        Assert.Equal(SyncOutcome.PartialSuccess, result.Outcome);
        Assert.Equal(2, result.LessonsAdded);
        Assert.Contains("permanent", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SyncFetchesMyEventsAndCachesOnlyOverlappingOccurrences()
    {
        DateOnly? requestedFrom = null;
        var harness = new Harness
        {
            Client =
            {
                TimetableHandler = (_, _, _, _, _) =>
                    Task.FromResult(TestData.Snapshot(Date, TimeSpan.FromHours(1))),
                MyEventsHandler = (_, _, from, _) =>
                {
                    requestedFrom = from;
                    return Task.FromResult<IReadOnlyList<SchoolEvent>>(
                    [
                        TestData.SchoolEvent(Date, id: "in-range", title: "School trip"),
                        TestData.SchoolEvent(Date.AddDays(60), id: "out-of-range", title: "Later")
                    ]);
                }
            }
        };

        var result = await harness.Sync.SyncAsync(SyncTrigger.Manual, CancellationToken.None);

        Assert.Equal(SyncOutcome.Success, result.Outcome);
        Assert.Equal(new DateOnly(2026, 9, 1), requestedFrom);
        Assert.Equal(1, harness.Client.MyEventsCalls);
        var cached = Assert.Single(await harness.Events.GetRangeAsync(
            harness.Account.Id, Date, Date, CancellationToken.None));
        Assert.Equal("School trip", cached.Title);
        Assert.Equal("školní akce", cached.TypeLabel);
    }

    [Fact]
    public async Task MyEventsFailureIsAWarningAndKeepsCachedEvents()
    {
        var harness = new Harness
        {
            Client =
            {
                TimetableHandler = (_, _, _, _, _) =>
                    Task.FromResult(TestData.Snapshot(Date, TimeSpan.FromHours(1))),
                MyEventsHandler = (_, _, _, _) =>
                    throw new BakalariApiException("events unavailable", 404)
            }
        };

        await harness.Events.ApplySnapshotAsync(
            harness.Account.Id,
            Date,
            Date,
            [TestData.SchoolEvent(Date)],
            DateTimeOffset.UtcNow,
            CancellationToken.None);

        var result = await harness.Sync.SyncAsync(SyncTrigger.Manual, CancellationToken.None);

        Assert.Equal(SyncOutcome.PartialSuccess, result.Outcome);
        Assert.Contains("events", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(2, result.LessonsAdded);
        Assert.Single(await harness.Events.GetRangeAsync(
            harness.Account.Id, Date, Date, CancellationToken.None));
    }

    private sealed class Harness
    {
        public Harness()
        {
            Account = TestData.Account();
            Accounts.SaveAsync(Account, makeActive: true, CancellationToken.None).GetAwaiter().GetResult();
            Tokens.Tokens[Account.Id] = TestData.ValidTokens(Time.GetUtcNow());

            var reconciler = new CalendarReconciler(
                Calendar,
                Mappings,
                Time,
                NullLogger<CalendarReconciler>.Instance);

            Sync = new TimetableSyncService(
                Accounts,
                Tokens,
                Client,
                Lessons,
                Events,
                Runs,
                Settings,
                reconciler,
                new LessonNormalizer(),
                Time,
                NullLogger<TimetableSyncService>.Instance);
        }

        public Account Account { get; }

        private ManualTimeProvider Time { get; } = new();

        public FakeAccountStore Accounts { get; } = new();

        private FakeTokenStore Tokens { get; } = new();

        public FakeBakalariClient Client { get; } = new();

        public InMemoryLessonRepository Lessons { get; } = new();

        public InMemorySchoolEventRepository Events { get; } = new();

        public InMemorySyncRunStore Runs { get; } = new();

        public InMemorySettingsStore Settings { get; } = new();

        public FakeCalendarService Calendar { get; } = new();

        public InMemoryCalendarMappingStore Mappings { get; } = new();

        public TimetableSyncService Sync { get; }
    }
}
