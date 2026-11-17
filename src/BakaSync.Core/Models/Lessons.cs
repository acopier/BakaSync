namespace BakaSync.Core.Models;

public enum LessonChangeType
{
    None = 0,
    Canceled = 1,
    Added = 2,
    Removed = 3,
    RoomChanged = 4,
    Substitution = 5,
    Moved = 6,
    Other = 7
}

/// <summary>
/// Normalized lesson stored locally and used as the single source of truth for
/// the timetable UI and calendar reconciliation.
/// </summary>
public sealed record Lesson
{
    public required string AccountId { get; init; }

    /// <summary>Stable per-account, per-date identity used for calendar mappings.</summary>
    public required string LessonKey { get; init; }

    public required DateOnly Date { get; init; }

    /// <summary>Bakaláři hour id. The human-readable period is <see cref="PeriodNumber"/>.</summary>
    public required int HourId { get; init; }

    public required int PeriodNumber { get; init; }

    public required DateTimeOffset StartsAt { get; init; }
    public required DateTimeOffset EndsAt { get; init; }

    public string? Subject { get; init; }
    public string? SubjectAbbrev { get; init; }
    public string? Teacher { get; init; }
    public string? TeacherAbbrev { get; init; }
    public string? Room { get; init; }
    public string? RoomAbbrev { get; init; }
    public string? Group { get; init; }
    public string? Theme { get; init; }

    public required LessonChangeType ChangeType { get; init; }
    public string? ChangeDescription { get; init; }

    /// <summary>Deterministic hash of the display-relevant fields.</summary>
    public required string RevisionHash { get; init; }

    public required DateTimeOffset LastSeenAtUtc { get; init; }

    public bool IsCanceled => ChangeType is LessonChangeType.Canceled or LessonChangeType.Removed;

    public string DisplaySubject => string.IsNullOrWhiteSpace(SubjectAbbrev)
        ? Subject ?? "?"
        : SubjectAbbrev;
}

public sealed record SyncDiff
{
    public int Added { get; init; }
    public int Updated { get; init; }
    public int Removed { get; init; }
    public int Unchanged { get; init; }

    public int TotalChanges => Added + Updated + Removed;
}
