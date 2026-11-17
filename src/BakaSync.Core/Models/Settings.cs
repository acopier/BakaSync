namespace BakaSync.Core.Models;

/// <summary>
/// User-visible settings. Stored in SQLite; never contains secrets.
/// </summary>
public sealed record AppSettings
{
    public int SyncPastDays { get; init; } = 7;
    public int SyncFutureDays { get; init; } = 28;

    public bool BackgroundSyncEnabled { get; init; } = true;
    public int BackgroundIntervalMinutes { get; init; } = 60;

    public bool CalendarSyncEnabled { get; init; }
    public string? CalendarId { get; init; }
    public string? CalendarName { get; init; }

    public bool IncludeCanceledInCalendar { get; init; } = true;

    public AppSettings Normalize()
    {
        return this with
        {
            SyncPastDays = Math.Clamp(SyncPastDays, 0, 60),
            SyncFutureDays = Math.Clamp(SyncFutureDays, 1, 120),
            BackgroundIntervalMinutes = Math.Clamp(BackgroundIntervalMinutes, 15, 24 * 60)
        };
    }
}
