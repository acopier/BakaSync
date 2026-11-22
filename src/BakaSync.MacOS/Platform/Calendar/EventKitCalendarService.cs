using BakaSync.Core.Abstractions;
using BakaSync.Core.Models;
using EventKit;
using Microsoft.Extensions.Logging;

namespace BakaSync.MacOS.Platform.Calendar;

/// <summary>
/// EventKit adapter. The store is only touched from the main thread because
/// EventKit and the requested access callback are not safe to drive from an
/// arbitrary worker thread.
/// </summary>
public sealed class EventKitCalendarService : ICalendarService
{
    private readonly ILogger<EventKitCalendarService> _log;

    public EventKitCalendarService(ILogger<EventKitCalendarService> log)
    {
        _log = log;
    }

    private EKEventStore Store => field ??= new EKEventStore();

    public Task<CalendarPermission> GetPermissionAsync(CancellationToken cancellationToken)
        => MainThread.RunAsync(
            () => Map(EKEventStore.GetAuthorizationStatus(EKEntityType.Event)),
            cancellationToken);

    public async Task<CalendarPermission> RequestAccessAsync(CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource<CalendarPermission>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        await MainThread.RunAsync(() =>
        {
            var status = EKEventStore.GetAuthorizationStatus(EKEntityType.Event);
            if (status != EKAuthorizationStatus.NotDetermined)
            {
                completion.TrySetResult(Map(status));
                return;
            }

            Store.RequestFullAccessToEvents((granted, error) =>
            {
                if (error is not null)
                {
                    _log.LogWarning(
                        "Calendar access request returned an error: {Error}",
                        error.LocalizedDescription);
                }

                completion.TrySetResult(granted ? CalendarPermission.Authorized : CalendarPermission.Denied);
            });
        }, cancellationToken).ConfigureAwait(false);

        await using var registration = cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
        return await completion.Task.ConfigureAwait(false);
    }

    public Task<IReadOnlyList<CalendarInfo>> GetCalendarsAsync(CancellationToken cancellationToken)
        => MainThread.RunAsync<IReadOnlyList<CalendarInfo>>(() =>
        {
            var calendars = Store.GetCalendars(EKEntityType.Event);
            var result = calendars
                .Select(calendar => new CalendarInfo(
                    calendar.CalendarIdentifier,
                    calendar.Title,
                    calendar.Source.Title,
                    calendar.AllowsContentModifications))
                .OrderBy(calendar => calendar.Title, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();

            return result;
        }, cancellationToken);

    public Task<CalendarWriteResult> UpsertEventAsync(
        CalendarEvent calendarEvent,
        string? existingEventId,
        CancellationToken cancellationToken)
        => MainThread.RunAsync(
            () => UpsertCore(calendarEvent, existingEventId),
            cancellationToken);

    public async Task DeleteEventAsync(string eventId, CancellationToken cancellationToken)
    {
        await MainThread.RunAsync(() => DeleteCore(eventId), cancellationToken).ConfigureAwait(false);
    }

    private CalendarWriteResult UpsertCore(CalendarEvent model, string? existingEventId)
    {
        if (string.IsNullOrWhiteSpace(model.CalendarId))
        {
            throw new InvalidOperationException("No destination calendar is configured.");
        }

        var calendar = Store.GetCalendar(model.CalendarId);
        if (calendar is null)
        {
            throw new InvalidOperationException("The selected calendar no longer exists.");
        }

        if (!calendar.AllowsContentModifications)
        {
            throw new InvalidOperationException("The selected calendar is read-only.");
        }

        var calendarEvent = string.IsNullOrWhiteSpace(existingEventId)
            ? null
            : Store.EventFromIdentifier(existingEventId);

        var created = calendarEvent is null;
        calendarEvent ??= EKEvent.FromStore(Store);

        calendarEvent.Calendar = calendar;
        calendarEvent.Title = model.Title;
        calendarEvent.Location = model.Location ?? string.Empty;
        calendarEvent.Notes = model.Notes ?? string.Empty;
        calendarEvent.AllDay = model.IsAllDay;

        if (model.IsAllDay)
        {
            var startLocal = model.StartsAt.ToLocalTime().Date;
            var endLocal = model.EndsAt.ToLocalTime().Date;

            // EventKit all-day ranges use an exclusive end date. An API end at
            // 23:59 on one day therefore becomes the following local midnight.
            var exclusiveEnd = endLocal.AddDays(1);

            var localCalendar = NSCalendar.CurrentCalendar;
            var startComponents = localCalendar.Components(
                NSCalendarUnit.Year | NSCalendarUnit.Month | NSCalendarUnit.Day,
                NSDate.Now);
            startComponents.Year = startLocal.Year;
            startComponents.Month = startLocal.Month;
            startComponents.Day = startLocal.Day;
            startComponents.Hour = 0;
            startComponents.Minute = 0;
            startComponents.Second = 0;

            var endComponents = localCalendar.Components(
                NSCalendarUnit.Year | NSCalendarUnit.Month | NSCalendarUnit.Day,
                NSDate.Now);
            endComponents.Year = exclusiveEnd.Year;
            endComponents.Month = exclusiveEnd.Month;
            endComponents.Day = exclusiveEnd.Day;
            endComponents.Hour = 0;
            endComponents.Minute = 0;
            endComponents.Second = 0;

            calendarEvent.StartDate = localCalendar.DateFromComponents(startComponents);
            calendarEvent.EndDate = localCalendar.DateFromComponents(endComponents);
        }
        else
        {
            calendarEvent.StartDate = NSDate.FromTimeIntervalSince1970(model.StartsAt.ToUnixTimeSeconds());
            calendarEvent.EndDate = NSDate.FromTimeIntervalSince1970(model.EndsAt.ToUnixTimeSeconds());
        }

        if (!Store.SaveEvent(calendarEvent, EKSpan.ThisEvent, commit: true, out var error))
        {
            var message = error.LocalizedDescription;
            throw new InvalidOperationException(message);
        }

        var eventId = calendarEvent.EventIdentifier;
        if (string.IsNullOrWhiteSpace(eventId))
        {
            throw new InvalidOperationException("EventKit did not return an identifier for the saved event.");
        }

        _log.LogDebug("Calendar event {EventId} was {Operation}", eventId, created ? "created" : "updated");
        return new CalendarWriteResult(eventId, calendar.CalendarIdentifier);
    }

    private bool DeleteCore(string eventId)
    {
        var calendarEvent = Store.EventFromIdentifier(eventId);
        if (calendarEvent is null)
        {
            _log.LogDebug("Calendar event {EventId} no longer exists", eventId);
            return true;
        }

        if (!Store.RemoveEvent(calendarEvent, EKSpan.ThisEvent, commit: true, out var error))
        {
            var message = error.LocalizedDescription;
            throw new InvalidOperationException(message);
        }

        return true;
    }

    private static CalendarPermission Map(EKAuthorizationStatus status) => status switch
    {
        EKAuthorizationStatus.Authorized => CalendarPermission.Authorized,
        EKAuthorizationStatus.WriteOnly => CalendarPermission.WriteOnly,
        EKAuthorizationStatus.Denied => CalendarPermission.Denied,
        EKAuthorizationStatus.Restricted => CalendarPermission.Restricted,
        _ => CalendarPermission.NotDetermined
    };
}
