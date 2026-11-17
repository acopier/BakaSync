using System.Globalization;
using BakaSync.Core.Models;

namespace BakaSync.Core.Sync;

/// <summary>
/// Converts raw Bakaláři timetable data into normalized, platform-neutral lessons.
/// </summary>
public sealed class LessonNormalizer
{
    public IReadOnlyList<Lesson> Normalize(
        Account account,
        TimetableSnapshot snapshot,
        IReadOnlyList<Substitution> substitutions,
        DateTimeOffset lastSeenAtUtc)
    {
        var hours = snapshot.Hours.ToDictionary(h => h.Id);
        var substitutionIndex = BuildSubstitutionIndex(substitutions);
        var lessons = new Dictionary<string, Lesson>(StringComparer.Ordinal);

        foreach (var day in snapshot.Days)
        {
            if (!day.IsWorkDay)
            {
                continue;
            }

            var dayOffset = day.UtcOffset ?? TimeZoneInfo.Local.GetUtcOffset(day.Date.ToDateTime(TimeOnly.MinValue));

            foreach (var atom in day.Atoms)
            {
                if (!hours.TryGetValue(atom.HourId, out var hour))
                {
                    continue;
                }

                if (!TryGetTimes(hour, day.Date, dayOffset, out var startsAt, out var endsAt))
                {
                    continue;
                }

                var periodNumber = TryParsePeriod(hour.Caption) ?? atom.HourId;
                var changeType = MapChangeType(atom.Change?.ChangeType);
                var description = atom.Change?.Description;

                if (changeType == LessonChangeType.None
                    && substitutionIndex.TryGetValue((day.Date, periodNumber), out var substitution))
                {
                    changeType = MapChangeType(substitution.ChangeType) is var mapped and not LessonChangeType.None
                        ? mapped
                        : LessonChangeType.Substitution;
                    description = substitution.Description ?? description;
                }

                var key = LessonKeys.CreateLessonKey(
                    day.Date,
                    atom.HourId,
                    atom.Id,
                    atom.GroupIds,
                    atom.SubjectId);

                var revisionHash = LessonKeys.Hash(
                    atom.SubjectAbbrev,
                    atom.SubjectName,
                    atom.TeacherAbbrev,
                    atom.RoomAbbrev,
                    atom.GroupName,
                    changeType.ToString(),
                    description,
                    atom.Theme,
                    startsAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
                    endsAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));

                lessons[key] = new Lesson
                {
                    AccountId = account.Id,
                    LessonKey = key,
                    Date = day.Date,
                    HourId = atom.HourId,
                    PeriodNumber = periodNumber,
                    StartsAt = startsAt,
                    EndsAt = endsAt,
                    Subject = atom.SubjectName,
                    SubjectAbbrev = atom.SubjectAbbrev,
                    Teacher = atom.TeacherName,
                    TeacherAbbrev = atom.TeacherAbbrev,
                    Room = atom.RoomName,
                    RoomAbbrev = atom.RoomAbbrev,
                    Group = atom.GroupName,
                    Theme = atom.Theme,
                    ChangeType = changeType,
                    ChangeDescription = description,
                    RevisionHash = revisionHash,
                    LastSeenAtUtc = lastSeenAtUtc
                };
            }
        }

        return
        [
            .. lessons.Values
                .OrderBy(l => l.StartsAt)
                .ThenBy(l => l.PeriodNumber)
        ];
    }

    private static Dictionary<(DateOnly Date, int Period), Substitution> BuildSubstitutionIndex(
        IReadOnlyList<Substitution> substitutions)
    {
        var index = new Dictionary<(DateOnly, int), Substitution>();
        foreach (var substitution in substitutions)
        {
            index[(substitution.Date, substitution.FirstPeriod)] = substitution;
        }

        return index;
    }

    private static bool TryGetTimes(
        TimetableHour hour,
        DateOnly date,
        TimeSpan offset,
        out DateTimeOffset startsAt,
        out DateTimeOffset endsAt)
    {
        startsAt = default;
        endsAt = default;

        if (!TryParseClock(hour.BeginTime, out var begin) || !TryParseClock(hour.EndTime, out var end))
        {
            return false;
        }

        var day = date.ToDateTime(TimeOnly.MinValue);
        startsAt = new DateTimeOffset(day.Add(begin), offset);
        endsAt = new DateTimeOffset(day.Add(end), offset);
        return endsAt > startsAt;
    }

    private static bool TryParseClock(string? value, out TimeSpan time)
    {
        time = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return TimeSpan.TryParse(value.Trim(), CultureInfo.InvariantCulture, out time)
               && time >= TimeSpan.Zero
               && time < TimeSpan.FromDays(1);
    }

    private static int? TryParsePeriod(string? caption)
    {
        if (string.IsNullOrWhiteSpace(caption))
        {
            return null;
        }

        return int.TryParse(caption.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
               && value >= 0
            ? value
            : null;
    }

    public static LessonChangeType MapChangeType(string? changeType)
    {
        if (string.IsNullOrWhiteSpace(changeType))
        {
            return LessonChangeType.None;
        }

        return changeType.Trim().ToLowerInvariant() switch
        {
            "canceled" or "cancelled" or "absence" or "absc" => LessonChangeType.Canceled,
            "added" => LessonChangeType.Added,
            "removed" => LessonChangeType.Removed,
            "roomchanged" or "roomchange" => LessonChangeType.RoomChanged,
            "substitution" or "substituted" => LessonChangeType.Substitution,
            "moved" => LessonChangeType.Moved,
            _ => LessonChangeType.Other
        };
    }
}
