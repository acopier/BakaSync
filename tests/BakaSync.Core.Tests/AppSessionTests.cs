using BakaSync.Core.App;
using BakaSync.Core.Models;
using BakaSync.Core.Sync;
using Microsoft.Extensions.Logging.Abstractions;

namespace BakaSync.Core.Tests;

public sealed class AppSessionTests
{
    private readonly FakeAccountStore _accounts = new();
    private readonly FakeTokenStore _tokens = new();
    private readonly FakeBakalariClient _client = new();
    private readonly InMemoryLessonRepository _lessons = new();
    private readonly InMemorySchoolEventRepository _events = new();
    private readonly InMemorySyncRunStore _runs = new();
    private readonly InMemorySettingsStore _settings = new();
    private readonly FakeCalendarService _calendar = new();
    private readonly InMemoryCalendarMappingStore _mappings = new();
    private readonly FakeBackgroundScheduler _scheduler = new();
    private readonly ManualTimeProvider _time = new();

    [Fact]
    public async Task LoginStoresTokensAndSchedulesBackgroundSynchronization()
    {
        var account = TestData.Account();
        var baseUrl = account.SchoolBaseUrl;

        _client.LoginHandler = (_, _, _, _) => Task.FromResult(new BakalariLoginResult
        {
            AccessToken = "access-new",
            RefreshToken = "refresh-new",
            ExpiresIn = TimeSpan.FromHours(1)
        });
        _client.UserHandler = (_, _, _) => Task.FromResult(new BakalariUser
        {
            UserId = account.UserId,
            FullName = account.DisplayName,
            ClassAbbrev = account.ClassName,
            SchoolName = account.SchoolName
        });
        _client.TimetableHandler = (_, _, _, _, _) => Task.FromResult(new TimetableSnapshot());

        var session = CreateSession();
        await session.InitializeAsync(CancellationToken.None);

        var signedIn = await session.LoginAsync(
            baseUrl,
            "student",
            "secret",
            CancellationToken.None);

        Assert.Equal(signedIn.Id, session.CurrentAccount?.Id);
        Assert.Equal("access-new", _tokens.Tokens[signedIn.Id].AccessToken);
        Assert.Equal("refresh-new", _tokens.Tokens[signedIn.Id].RefreshToken);
        Assert.True(_scheduler.Initialized);
        Assert.Equal(TimeSpan.FromMinutes(60), _scheduler.ScheduledInterval);
        Assert.Equal(1, _client.TimetableCalls);
        Assert.DoesNotContain("secret", _runs.Runs.Select(run => run.Message ?? string.Empty));
    }

    [Fact]
    public async Task LogoutRemovesTokensMappingsAndCache()
    {
        var account = await SeedSignedInAccountAsync();
        _mappings.Mappings[MappingKey(account)] = new CalendarMapping
        {
            AccountId = account.Id,
            MappingKey = MappingKey(account),
            EventId = "evt-1",
            CalendarId = "cal-1",
            ContentHash = "hash",
            UpdatedAtUtc = _time.GetUtcNow()
        };

        var session = CreateSession();
        await session.InitializeAsync(CancellationToken.None);
        await session.LogoutAsync(removeManagedCalendarEvents: false, CancellationToken.None);

        Assert.Null(session.CurrentAccount);
        Assert.DoesNotContain(account.Id, _tokens.Tokens.Keys);
        Assert.Empty(_mappings.Mappings);
        Assert.True(_scheduler.CancelCount > 0);
    }

    [Fact]
    public async Task LogoutCancelsARunningSynchronizationBeforeDeletingData()
    {
        var account = await SeedSignedInAccountAsync();
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        _client.TimetableHandler = async (_, _, _, _, cancellationToken) =>
        {
            started.TrySetResult(true);
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new TimetableSnapshot();
        };

        var session = CreateSession();
        await session.InitializeAsync(CancellationToken.None);

        var sync = session.SyncNowAsync(SyncTrigger.Manual, CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await session.LogoutAsync(removeManagedCalendarEvents: false, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));

        var result = await sync.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(SyncOutcome.Skipped, result.Outcome);
        Assert.Null(session.CurrentAccount);
        Assert.DoesNotContain(account.Id, _tokens.Tokens.Keys);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RebuildRemovesMappingsOnlyWhenEventRemovalSucceeds(bool failDeletes)
    {
        var account = await SeedSignedInAccountAsync();
        var mappingKey = MappingKey(account);
        _mappings.Mappings[mappingKey] = new CalendarMapping
        {
            AccountId = account.Id,
            MappingKey = mappingKey,
            EventId = "evt-1",
            CalendarId = "cal-1",
            ContentHash = "hash",
            UpdatedAtUtc = _time.GetUtcNow()
        };

        _calendar.FailDeletes = failDeletes;
        _client.TimetableHandler = (_, _, _, _, _) => Task.FromResult(new TimetableSnapshot());

        var session = CreateSession();
        await session.InitializeAsync(CancellationToken.None);

        var result = await session.RebuildCalendarAsync(CancellationToken.None);

        Assert.Equal(SyncOutcome.Success, result.Outcome);
        Assert.Equal(failDeletes ? 1 : 0, _mappings.Mappings.Count);
        Assert.Equal(failDeletes ? 0 : 1, _calendar.Deletes.Count);
    }

    [Fact]
    public async Task EventsAreReadFromTheActiveAccountsCache()
    {
        var account = await SeedSignedInAccountAsync();
        var date = new DateOnly(2026, 11, 17);
        await _events.ApplySnapshotAsync(
            account.Id,
            date,
            date,
            [TestData.SchoolEvent(date, title: "School trip")],
            _time.GetUtcNow(),
            CancellationToken.None);

        var session = CreateSession();
        await session.InitializeAsync(CancellationToken.None);

        var schoolEvent = Assert.Single(await session.GetEventsAsync(date, date, CancellationToken.None));
        Assert.Equal("School trip", schoolEvent.Title);
        Assert.Equal("školní akce", schoolEvent.TypeLabel);
    }

    private async Task<Account> SeedSignedInAccountAsync()
    {
        var account = TestData.Account();
        await _accounts.SaveAsync(account, makeActive: true, CancellationToken.None);
        await _tokens.SaveAsync(
            account.Id,
            TestData.ValidTokens(_time.GetUtcNow()),
            CancellationToken.None);

        return account;
    }

    private static string MappingKey(Account account)
        => LessonKeys.CreateMappingKey(account.Id, "20261117-3-m");

    private AppSession CreateSession()
    {
        var calendar = new CalendarReconciler(
            _calendar,
            _mappings,
            _time,
            NullLogger<CalendarReconciler>.Instance);

        var sync = new TimetableSyncService(
            _accounts,
            _tokens,
            _client,
            _lessons,
            _events,
            _runs,
            _settings,
            calendar,
            new LessonNormalizer(),
            _time,
            NullLogger<TimetableSyncService>.Instance);

        return new AppSession(
            _accounts,
            _tokens,
            _client,
            _lessons,
            _events,
            _runs,
            _settings,
            _calendar,
            _mappings,
            sync,
            _scheduler,
            _time,
            NullLogger<AppSession>.Instance);
    }
}
