using BakaSync.Core.Abstractions;
using BakaSync.Core.Models;
using BakaSync.Core.Sync;
using BakaSync.Core.Validation;
using Microsoft.Extensions.Logging;

namespace BakaSync.Core.App;

/// <summary>
/// Application facade shared by the macOS UI, the menu-bar presence and the
/// background scheduler. Future front ends can reuse it unchanged.
/// </summary>
public sealed class AppSession
{
    private readonly IAccountStore _accounts;
    private readonly ITokenStore _tokens;
    private readonly IBakalariClient _client;
    private readonly ILessonRepository _lessons;
    private readonly ISchoolEventRepository _events;
    private readonly ISyncRunStore _runs;
    private readonly ISettingsStore _settingsStore;
    private readonly ICalendarService _calendar;
    private readonly ICalendarMappingStore _calendarMappings;
    private readonly TimetableSyncService _sync;
    private readonly IBackgroundSyncScheduler _scheduler;
    private readonly TimeProvider _time;
    private readonly ILogger<AppSession> _log;
    private readonly Lock _syncCancellationGate = new();
    private readonly Dictionary<CancellationTokenSource, TaskCompletionSource<bool>> _activeSyncs = [];

    public AppSession(
        IAccountStore accounts,
        ITokenStore tokens,
        IBakalariClient client,
        ILessonRepository lessons,
        ISchoolEventRepository events,
        ISyncRunStore runs,
        ISettingsStore settingsStore,
        ICalendarService calendar,
        ICalendarMappingStore calendarMappings,
        TimetableSyncService sync,
        IBackgroundSyncScheduler scheduler,
        TimeProvider time,
        ILogger<AppSession> log)
    {
        _accounts = accounts;
        _tokens = tokens;
        _client = client;
        _lessons = lessons;
        _events = events;
        _runs = runs;
        _settingsStore = settingsStore;
        _calendar = calendar;
        _calendarMappings = calendarMappings;
        _sync = sync;
        _scheduler = scheduler;
        _time = time;
        _log = log;
    }

    public Account? CurrentAccount { get; private set; }

    public AppSettings Settings { get; private set; } = new();

    public event EventHandler<PresenceState>? StateChanged;

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        CurrentAccount = await _accounts.GetActiveAsync(cancellationToken);
        Settings = (await _settingsStore.GetAsync(cancellationToken)).Normalize();

        await _scheduler.InitializeAsync(cancellationToken);
        if (CurrentAccount is not null && Settings.BackgroundSyncEnabled)
        {
            await _scheduler.ScheduleAsync(BackgroundInterval, cancellationToken);
        }
        else
        {
            await _scheduler.CancelAsync(cancellationToken);
        }

        Raise(CurrentAccount is null
            ? PresenceState.SignedOut()
            : new PresenceState(PresenceKind.Idle, "Ready", _time.GetUtcNow()));
    }

    public async Task<Account> LoginAsync(
        Uri schoolBaseUrl,
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        Raise(new PresenceState(PresenceKind.Syncing, "Signing in…", _time.GetUtcNow()));

        var login = await _client.LoginAsync(schoolBaseUrl, username, password, cancellationToken);
        var user = await _client.GetUserAsync(schoolBaseUrl, login.AccessToken, cancellationToken);
        var accountId = SchoolUrl.CreateAccountId(schoolBaseUrl, user.UserId);

        var account = new Account
        {
            Id = accountId,
            SchoolBaseUrl = schoolBaseUrl,
            UserId = user.UserId,
            DisplayName = user.FullName,
            ClassName = string.IsNullOrWhiteSpace(user.ClassAbbrev) ? user.ClassName : user.ClassAbbrev,
            SchoolName = user.SchoolName,
            CreatedAtUtc = _time.GetUtcNow()
        };

        await _accounts.SaveAsync(account, makeActive: true, cancellationToken);
        await _tokens.SaveAsync(accountId, login.ToTokenSet(_time.GetUtcNow()), cancellationToken);
        CurrentAccount = account;

        await _scheduler.InitializeAsync(cancellationToken);
        if (Settings.BackgroundSyncEnabled)
        {
            await _scheduler.ScheduleAsync(BackgroundInterval, cancellationToken);
        }

        Raise(new PresenceState(PresenceKind.Success, $"Signed in as {user.FullName ?? user.UserId}",
            _time.GetUtcNow()));

        try
        {
            await SyncNowAsync(SyncTrigger.Login, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Initial synchronization after login failed");
        }

        return account;
    }

    public async Task LogoutAsync(bool removeManagedCalendarEvents, CancellationToken cancellationToken)
    {
        if (CurrentAccount is null)
        {
            return;
        }

        var account = CurrentAccount;

        // Block new syncs, cancel the running one, and wait for it to unwind
        // before deleting data it could otherwise write back.
        CurrentAccount = null;
        await CancelActiveSyncsAsync().ConfigureAwait(false);
        await _scheduler.CancelAsync(cancellationToken).ConfigureAwait(false);

        if (removeManagedCalendarEvents)
        {
            await RemoveManagedCalendarEventsAsync(account, cancellationToken, deleteMappings: false);
        }

        await _calendarMappings.DeleteForAccountAsync(account.Id, cancellationToken);
        await _tokens.DeleteAsync(account.Id, cancellationToken);
        await _accounts.DeleteAsync(account.Id, cancellationToken);

        Raise(PresenceState.SignedOut());
    }

    /// <summary>
    /// Deletes every event BakaSync owns and synchronizes again so the selected
    /// calendar is rebuilt from the locally cached timetable.
    /// </summary>
    public async Task<SyncResult> RebuildCalendarAsync(CancellationToken cancellationToken)
    {
        var account = CurrentAccount;
        if (account is null)
        {
            var skipped = SyncResult.Skipped("No account is signed in.", _time.GetUtcNow());
            Raise(PresenceState.SignedOut());
            return skipped;
        }

        Raise(new PresenceState(PresenceKind.Syncing, "Rebuilding calendar events…", _time.GetUtcNow()));
        await RemoveManagedCalendarEventsAsync(account, cancellationToken, deleteMappings: true);
        return await SyncNowAsync(SyncTrigger.Manual, cancellationToken);
    }

    private async Task RemoveManagedCalendarEventsAsync(
        Account account,
        CancellationToken cancellationToken,
        bool deleteMappings)
    {
        var mappings = await _calendarMappings.GetForAccountAsync(account.Id, cancellationToken);
        foreach (var mapping in mappings)
        {
            try
            {
                await _calendar.DeleteEventAsync(mapping.EventId, cancellationToken);

                // Keep the mapping when deletion fails so the reconciler can
                // update the existing event instead of creating a duplicate.
                if (deleteMappings)
                {
                    await _calendarMappings.DeleteAsync(account.Id, mapping.MappingKey, cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Could not remove managed calendar event during cleanup");
            }
        }
    }

    public async Task<SyncResult> SyncNowAsync(SyncTrigger trigger, CancellationToken cancellationToken)
    {
        if (CurrentAccount is null)
        {
            var skipped = SyncResult.Skipped("No account is signed in.", _time.GetUtcNow());
            Raise(PresenceState.SignedOut());
            return skipped;
        }

        Raise(new PresenceState(PresenceKind.Syncing, "Synchronizing…", _time.GetUtcNow()));

        var linked = BeginSync(cancellationToken);
        try
        {
            if (CurrentAccount is null)
            {
                return SyncResult.Skipped("No account is signed in.", _time.GetUtcNow());
            }

            var result = await _sync.SyncAsync(trigger, linked.Token);
            Raise(ToPresence(result));
            return result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Logout or shutdown cancelled the internal token. This is not a
            // failure of the sync itself and must not escape to the UI.
            return SyncResult.Skipped("Synchronization was cancelled.", _time.GetUtcNow());
        }
        finally
        {
            EndSync(linked);
        }
    }

    public async Task SaveSettingsAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        var normalized = settings.Normalize();
        await _settingsStore.SaveAsync(normalized, cancellationToken);
        Settings = normalized;

        if (CurrentAccount is not null && normalized.BackgroundSyncEnabled)
        {
            await _scheduler.ScheduleAsync(BackgroundInterval, cancellationToken);
        }
        else
        {
            await _scheduler.CancelAsync(cancellationToken);
        }

        Raise(new PresenceState(PresenceKind.Idle, "Settings saved", _time.GetUtcNow()));
    }

    public Task<IReadOnlyList<Lesson>> GetLessonsAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
        => CurrentAccount is null
            ? Task.FromResult<IReadOnlyList<Lesson>>([])
            : _lessons.GetRangeAsync(CurrentAccount.Id, from, to, cancellationToken);

    public Task<IReadOnlyList<SchoolEvent>> GetEventsAsync(
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
        => CurrentAccount is null
            ? Task.FromResult<IReadOnlyList<SchoolEvent>>([])
            : _events.GetRangeAsync(CurrentAccount.Id, from, to, cancellationToken);

    public Task<IReadOnlyList<SyncRun>> GetRecentRunsAsync(int limit, CancellationToken cancellationToken)
        => CurrentAccount is null
            ? Task.FromResult<IReadOnlyList<SyncRun>>([])
            : _runs.GetRecentAsync(CurrentAccount.Id, limit, cancellationToken);

    public Task<CalendarPermission> GetCalendarPermissionAsync(CancellationToken cancellationToken)
        => _calendar.GetPermissionAsync(cancellationToken);

    public Task<CalendarPermission> RequestCalendarAccessAsync(CancellationToken cancellationToken)
        => _calendar.RequestAccessAsync(cancellationToken);

    public Task<IReadOnlyList<CalendarInfo>> GetCalendarsAsync(CancellationToken cancellationToken)
        => _calendar.GetCalendarsAsync(cancellationToken);

    public Task<AppSettings> ReloadSettingsAsync(CancellationToken cancellationToken)
        => _settingsStore.GetAsync(cancellationToken);

    public TimeSpan BackgroundInterval => TimeSpan.FromMinutes(Settings.BackgroundIntervalMinutes);

    private CancellationTokenSource BeginSync(CancellationToken cancellationToken)
    {
        var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lock (_syncCancellationGate)
        {
            _activeSyncs[linked] = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
        }

        return linked;
    }

    private void EndSync(CancellationTokenSource linked)
    {
        TaskCompletionSource<bool>? completed = null;
        lock (_syncCancellationGate)
        {
            if (_activeSyncs.Remove(linked, out var completion))
            {
                completed = completion;
            }
        }

        completed?.TrySetResult(true);
        linked.Dispose();
    }

    private async Task CancelActiveSyncsAsync()
    {
        KeyValuePair<CancellationTokenSource, TaskCompletionSource<bool>>[] active;
        lock (_syncCancellationGate)
        {
            active = [.. _activeSyncs];
        }

        foreach (var (sync, _) in active)
        {
            try
            {
                await sync.CancelAsync();
            }
            catch (ObjectDisposedException)
            {
                // The synchronization finished while logout was starting.
            }
        }

        foreach (var (_, completed) in active)
        {
            await completed.Task.ConfigureAwait(false);
        }
    }

    private void Raise(PresenceState state) => StateChanged?.Invoke(this, state);

    private PresenceState ToPresence(SyncResult result)
    {
        var now = _time.GetUtcNow();
        return result.Outcome switch
        {
            SyncOutcome.Success => new PresenceState(
                PresenceKind.Success,
                $"Synced · {result.LessonsAdded} new, {result.LessonsUpdated} changed",
                now),
            SyncOutcome.PartialSuccess => new PresenceState(
                PresenceKind.Warning,
                result.Message ?? "Synced with warnings",
                now),
            SyncOutcome.AuthenticationFailure => new PresenceState(
                PresenceKind.Error,
                result.Message ?? "Session expired. Sign in again.",
                now),
            SyncOutcome.RetryableFailure => new PresenceState(
                PresenceKind.Warning,
                result.Message ?? "Sync failed; it will be retried.",
                now),
            SyncOutcome.Skipped => new PresenceState(PresenceKind.SignedOut, result.Message ?? "Skipped", now),
            _ => new PresenceState(PresenceKind.Error, result.Message ?? "Synchronization failed", now)
        };
    }
}
