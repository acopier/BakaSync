namespace BakaSync.Core.Models;

public enum AbsenceCoverage
{
    None = 0,
    Partial = 1,
    FullDay = 2
}

public sealed record ClassAbsence
{
    public required DateOnly Date { get; init; }
    public required AbsenceCoverage Coverage { get; init; }
    public required IReadOnlyList<Lesson> CanceledLessons { get; init; }
    public string? Description { get; init; }

    public TimeSpan? StartsAtOffset => CanceledLessons.Count == 0
        ? null
        : CanceledLessons.Min(l => l.StartsAt).Offset;

    public DateTimeOffset? StartsAt => CanceledLessons.Count == 0
        ? null
        : CanceledLessons.Min(l => l.StartsAt);

    public DateTimeOffset? EndsAt => CanceledLessons.Count == 0
        ? null
        : CanceledLessons.Max(l => l.EndsAt);
}
