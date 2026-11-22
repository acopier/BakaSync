using System.Text.Json.Serialization;

namespace BakaSync.Core.Models;

/// <summary>
/// A Bakaláři "My Events" entry. Events are cached separately from lessons and
/// shown alongside the timetable; they are not written to the managed calendar.
/// </summary>
public sealed record SchoolEvent
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public string? Description { get; init; }
    public IReadOnlyList<SchoolEventTime> Times { get; init; } = [];
    public SchoolEventType? EventType { get; init; }
    public IReadOnlyList<SchoolEventEntity> Classes { get; init; } = [];
    public IReadOnlyList<SchoolEventEntity> Teachers { get; init; } = [];
    public IReadOnlyList<SchoolEventEntity> Rooms { get; init; } = [];
    public IReadOnlyList<SchoolEventEntity> Students { get; init; } = [];
    public string? Note { get; init; }
    public DateTimeOffset? ChangedAt { get; init; }

    public bool OccursOn(DateOnly date) => Times.Any(time => time.OccursOn(date));

    public bool Overlaps(DateOnly from, DateOnly to) => Times.Any(time => time.Overlaps(from, to));

    public IReadOnlyList<SchoolEventTime> TimesOn(DateOnly date) =>
    [
        .. Times
            .Where(time => time.OccursOn(date))
            .OrderBy(time => time.WholeDay ? 0 : 1)
            .ThenBy(time => time.StartsAt)
    ];

    [JsonIgnore]
    public string? TypeLabel => EventType?.Name ?? EventType?.Abbrev;

    [JsonIgnore]
    public string? Location => JoinNames(Rooms);

    private static string? JoinNames(IReadOnlyList<SchoolEventEntity> entities)
    {
        var names = entities
            .Select(entity => string.IsNullOrWhiteSpace(entity.Abbrev) ? entity.Name : entity.Abbrev)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return names.Length == 0 ? null : string.Join(", ", names);
    }
}

public sealed record SchoolEventTime
{
    public required bool WholeDay { get; init; }
    public required DateTimeOffset StartsAt { get; init; }
    public required DateTimeOffset EndsAt { get; init; }

    [JsonIgnore]
    public DateOnly StartDate => DateOnly.FromDateTime(StartsAt.DateTime);

    [JsonIgnore]
    public DateOnly EndDate => DateOnly.FromDateTime(EndsAt.DateTime);

    public bool OccursOn(DateOnly date) => date >= StartDate && date <= EndDate;

    public bool Overlaps(DateOnly from, DateOnly to) => EndDate >= from && StartDate <= to;
}

public sealed record SchoolEventType
{
    public string? Id { get; init; }
    public string? Abbrev { get; init; }
    public string? Name { get; init; }
}

public sealed record SchoolEventEntity
{
    public string? Id { get; init; }
    public string? Abbrev { get; init; }
    public string? Name { get; init; }
}
