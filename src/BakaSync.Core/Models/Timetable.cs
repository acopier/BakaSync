namespace BakaSync.Core.Models;

/// <summary>
/// A single week (or partial week) returned by the Bakaláři timetable endpoints.
/// Names are already resolved by the API client from the top-level lookup tables.
/// </summary>
public sealed record TimetableSnapshot
{
    public IReadOnlyList<TimetableDay> Days { get; init; } = [];
    public IReadOnlyList<TimetableHour> Hours { get; init; } = [];
    public DateTimeOffset RetrievedAtUtc { get; init; }
}

public sealed record TimetableHour
{
    public required int Id { get; init; }
    public string? Caption { get; init; }
    public string? BeginTime { get; init; }
    public string? EndTime { get; init; }
}

public sealed record TimetableDay
{
    public required DateOnly Date { get; init; }

    /// <summary>Offset reported by the school server, used to build correct absolute times.</summary>
    public TimeSpan? UtcOffset { get; init; }

    public int DayOfWeek { get; init; }
    public string? DayType { get; init; }
    public string? Description { get; init; }
    public IReadOnlyList<TimetableAtom> Atoms { get; init; } = [];

    public bool IsWorkDay => string.IsNullOrWhiteSpace(DayType)
        || string.Equals(DayType, "WorkDay", StringComparison.OrdinalIgnoreCase);
}

public sealed record TimetableAtom
{
    public string? Id { get; init; }
    public required int HourId { get; init; }
    public IReadOnlyList<string> GroupIds { get; init; } = [];
    public string? SubjectId { get; init; }
    public string? SubjectName { get; init; }
    public string? SubjectAbbrev { get; init; }
    public string? TeacherId { get; init; }
    public string? TeacherName { get; init; }
    public string? TeacherAbbrev { get; init; }
    public string? RoomId { get; init; }
    public string? RoomName { get; init; }
    public string? RoomAbbrev { get; init; }
    public string? GroupName { get; init; }
    public string? Theme { get; init; }
    public TimetableChange? Change { get; init; }
}

public sealed record TimetableChange
{
    public string? ChangeType { get; init; }
    public string? Description { get; init; }
    public string? Hours { get; init; }
    public string? Time { get; init; }
    public DateOnly? Day { get; init; }
    public string? Subject { get; init; }
    public string? TypeName { get; init; }
    public string? TypeAbbrev { get; init; }
}

public sealed record Substitution
{
    public required DateOnly Date { get; init; }
    public required int FirstPeriod { get; init; }
    public string? Hours { get; init; }
    public string? ChangeType { get; init; }
    public string? Description { get; init; }
    public string? Time { get; init; }
}
