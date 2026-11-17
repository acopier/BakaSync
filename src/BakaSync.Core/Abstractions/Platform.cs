using BakaSync.Core.Models;

namespace BakaSync.Core.Abstractions;

/// <summary>
/// Platform calendar adapter. Implementations must only touch events they own
/// (matched through the deterministic mapping key / managed marker).
/// </summary>
public interface ICalendarService
{
    Task<CalendarPermission> RequestAccessAsync(CancellationToken cancellationToken);

    Task<CalendarPermission> GetPermissionAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<CalendarInfo>> GetCalendarsAsync(CancellationToken cancellationToken);

    Task<CalendarWriteResult> UpsertEventAsync(
        CalendarEvent calendarEvent,
        string? existingEventId,
        CancellationToken cancellationToken);

    Task DeleteEventAsync(string eventId, CancellationToken cancellationToken);
}

/// <summary>
/// OS-managed background scheduling. Implementations decide how the platform
/// runs the work; the shared sync engine only supplies the work delegate.
/// </summary>
public interface IBackgroundSyncScheduler
{
    Task InitializeAsync(CancellationToken cancellationToken);

    Task ScheduleAsync(TimeSpan interval, CancellationToken cancellationToken);

    Task CancelAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Menu-bar / tray / notification presence surface.
/// </summary>
public interface IApplicationPresence
{
    Task InitializeAsync(CancellationToken cancellationToken);

    Task UpdateAsync(PresenceState state, CancellationToken cancellationToken);

    Task ShowMainWindowAsync(CancellationToken cancellationToken);

    Task HideMainWindowAsync(CancellationToken cancellationToken);
}
