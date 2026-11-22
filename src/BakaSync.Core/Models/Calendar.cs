namespace BakaSync.Core.Models;

public enum CalendarPermission
{
    NotDetermined = 0,
    Denied = 1,
    Restricted = 2,
    Authorized = 3,
    WriteOnly = 4
}

public sealed record CalendarInfo(
    string Id,
    string Title,
    string? Source,
    bool CanModify);

public sealed record CalendarEvent
{
    public required string MappingKey { get; init; }
    public required string Title { get; init; }
    public required DateTimeOffset StartsAt { get; init; }
    public required DateTimeOffset EndsAt { get; init; }
    public string? Location { get; init; }
    public string? Notes { get; init; }
    public string? CalendarId { get; init; }
    public bool IsCanceled { get; init; }
    public bool IsAllDay { get; init; }
}

public sealed record CalendarWriteResult(string EventId, string? CalendarId);

public sealed record CalendarMapping
{
    public required string AccountId { get; init; }
    public required string MappingKey { get; init; }
    public required string EventId { get; init; }
    public string? CalendarId { get; init; }
    public required string ContentHash { get; init; }
    public required DateTimeOffset UpdatedAtUtc { get; init; }
}

public sealed record CalendarReconcileResult
{
    public int Added { get; init; }
    public int Updated { get; init; }
    public int Removed { get; init; }
    public int Skipped { get; init; }
    public string? Message { get; init; }

    public static CalendarReconcileResult SkippedBecause(string message) => new() { Message = message };
}
