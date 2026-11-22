using BakaSync.Core.Abstractions;
using BakaSync.Core.Models;
using Microsoft.Extensions.Logging;

namespace BakaSync.Core.Sync;

/// <summary>
/// Idempotent timetable and school-event synchronization. Safe to invoke from
/// the foreground, a manual action, or an OS background scheduler.
/// </summary>
public sealed class TimetableSyncService
{
    private readonly IAccountStore _accounts;
    private readonly ITokenStore _tokens;
    private readonly IBakalariClient _client;
    private readonly ILessonRepository _lessons;
    private readonly ISchoolEventRepository _events;
    private readonly ISyncRunStore _runs;
    private readonly ISettingsStore _settings;
    private readonly CalendarReconciler _calendar;
    private readonly LessonNormalizer _normalizer;
    private readonly TimeProvider _time;
    private readonly ILogger<TimetableSyncService> _log;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public TimetableSyncService(
        IAccountStore accounts,
        ITokenStore tokens,
        IBakalariClient client,
        ILessonRepository lessons,
        ISchoolEventRepository events,
        ISyncRunStore runs,
        ISettingsStore settings,
        CalendarReconciler calendar,
        LessonNormalizer normalizer,
        TimeProvider time,
        ILogger<TimetableSyncService> log)
    {
        _accounts = accounts;
        _tokens = tokens;
        _client = client;
        _lessons = lessons;
        _events = events;
        _runs = runs;
        _settings = settings;
        _calendar = calendar;
        _normalizer = normalizer;
        _time = time;
        _log = log;
    }

    public async Task<SyncResult> SyncAsync(SyncTrigger trigger, CancellationToken cancellationToken)
    {
        var startedAt = _time.GetUtcNow();
        await _gate.WaitAsync(cancellationToken);

        string? accountId = null;
        try
        {
            var account = await _accounts.GetActiveAsync(cancellationToken);
            if (account is null)
            {
                return SyncResult.Skipped("No account is signed in.", startedAt);
            }

            accountId = account.Id;
            var settings = (await _settings.GetAsync(cancellationToken)).Normalize();
            var today = DateOnly.FromDateTime(_time.GetLocalNow().DateTime);

            // Czech school year: 1 September through 30 June. The permanent
            // timetable supplies every ordinary week; actual timetable days
            // below replace/override it as exceptions.
            var (from, to) = SchoolYear.RangeContaining(today);

            var session = new BakalariSession(_client, _tokens, account, _time);
            var snapshot = await session.GetTimetableAsync(from, to, cancellationToken);

            string? warning = null;

            try
            {
                var permanent = await session.GetPermanentTimetableAsync(cancellationToken);
                snapshot = TimetableMerge.FillMissing(snapshot, permanent, from, to);
            }
            catch (BakalariAuthenticationException)
            {
                throw;
            }
            catch (BakalariException ex)
            {
                warning = "The permanent timetable could not be loaded.";
                _log.LogDebug(ex, "Permanent timetable unavailable");
            }

            IReadOnlyList<Substitution> substitutions = [];
            try
            {
                substitutions = await session.GetSubstitutionsAsync(from, cancellationToken);
            }
            catch (BakalariAuthenticationException)
            {
                throw;
            }
            catch (BakalariException ex)
            {
                warning ??= "Substitutions could not be loaded.";
                _log.LogDebug(ex, "Substitutions unavailable");
            }

            var normalized = _normalizer.Normalize(account, snapshot, substitutions, _time.GetUtcNow());
            var diff = await _lessons.ApplySnapshotAsync(account.Id, from, to, normalized, cancellationToken);

            try
            {
                var schoolEvents = await session.GetMyEventsAsync(from, cancellationToken);
                await _events.ApplySnapshotAsync(
                    account.Id,
                    from,
                    to,
                    schoolEvents,
                    _time.GetUtcNow(),
                    cancellationToken);
            }
            catch (BakalariAuthenticationException)
            {
                throw;
            }
            catch (BakalariException ex)
            {
                warning ??= "My events could not be loaded.";
                _log.LogWarning(ex, "My events unavailable: {Message}", ex.Message);
            }
            catch (Exception ex)
            {
                warning ??= "My events could not be cached.";
                _log.LogError(ex, "My events cache failed after API fetch");
            }

            var calendarResult = new CalendarReconcileResult();
            IReadOnlyList<SchoolEvent> cachedEvents = [];
            if (settings.CalendarSyncEnabled && (settings.SyncMyEventsToCalendar || settings.ShowClassAbsenceInCalendar))
            {
                cachedEvents = await _events.GetRangeAsync(account.Id, from, to, cancellationToken);
            }

            var absences = AbsenceCalculator.Calculate(
                normalized,
                includeFullDay: settings.CountFullDayClassAbsence,
                includePartial: settings.CountPartialClassAbsence);

            if (settings.CalendarSyncEnabled)
            {
                try
                {
                    calendarResult = await _calendar.ReconcileAsync(
                        account,
                        normalized,
                        settings,
                        cancellationToken,
                        cachedEvents,
                        absences);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    warning ??= "Calendar synchronization failed.";
                    _log.LogWarning(ex, "Calendar reconciliation failed");
                }

                if (calendarResult.Message is not null)
                {
                    warning ??= calendarResult.Message;
                }
            }

            var completedAt = _time.GetUtcNow();
            var result = new SyncResult
            {
                Outcome = warning is null ? SyncOutcome.Success : SyncOutcome.PartialSuccess,
                Message = warning,
                LessonsAdded = diff.Added,
                LessonsUpdated = diff.Updated,
                LessonsRemoved = diff.Removed,
                CalendarAdded = calendarResult.Added,
                CalendarUpdated = calendarResult.Updated,
                CalendarRemoved = calendarResult.Removed,
                StartedAtUtc = startedAt,
                Duration = completedAt - startedAt
            };

            await RecordRunAsync(account.Id, trigger, result, completedAt, cancellationToken);
            return result;
        }
        catch (BakalariAuthenticationException ex)
        {
            return await FailAsync(accountId, trigger, startedAt, SyncOutcome.AuthenticationFailure, ex.Message, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (BakalariNetworkException ex)
        {
            return await FailAsync(accountId, trigger, startedAt, SyncOutcome.RetryableFailure, ex.Message, cancellationToken);
        }
        catch (BakalariApiException ex)
        {
            var outcome = ex.IsTransient || ex.StatusCode is null or >= 500
                ? SyncOutcome.RetryableFailure
                : SyncOutcome.PermanentFailure;
            return await FailAsync(accountId, trigger, startedAt, outcome, ex.Message, cancellationToken);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Timetable synchronization failed");
            return await FailAsync(accountId, trigger, startedAt, SyncOutcome.PermanentFailure, ex.Message, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<SyncResult> FailAsync(
        string? accountId,
        SyncTrigger trigger,
        DateTimeOffset startedAt,
        SyncOutcome outcome,
        string message,
        CancellationToken cancellationToken)
    {
        var completedAt = _time.GetUtcNow();
        var result = new SyncResult
        {
            Outcome = outcome,
            Message = message,
            StartedAtUtc = startedAt,
            Duration = completedAt - startedAt
        };

        if (accountId is not null)
        {
            await RecordRunAsync(accountId, trigger, result, completedAt, cancellationToken);
        }

        return result;
    }

    private async Task RecordRunAsync(
        string accountId,
        SyncTrigger trigger,
        SyncResult result,
        DateTimeOffset completedAt,
        CancellationToken cancellationToken)
    {
        try
        {
            await _runs.RecordAsync(
                new SyncRun
                {
                    AccountId = accountId,
                    Trigger = trigger,
                    Outcome = result.Outcome,
                    Message = result.Message,
                    LessonsAdded = result.LessonsAdded,
                    LessonsUpdated = result.LessonsUpdated,
                    LessonsRemoved = result.LessonsRemoved,
                    CalendarAdded = result.CalendarAdded,
                    CalendarUpdated = result.CalendarUpdated,
                    CalendarRemoved = result.CalendarRemoved,
                    StartedAtUtc = result.StartedAtUtc,
                    CompletedAtUtc = completedAt,
                    DurationMs = (long)result.Duration.TotalMilliseconds
                },
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Failed to persist sync run");
        }
    }
}
