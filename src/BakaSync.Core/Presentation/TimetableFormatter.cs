using System.Globalization;
using System.Text;
using BakaSync.Core.Models;

namespace BakaSync.Core.Presentation;

/// <summary>
/// Portable timetable rendering used by the AppKit text views. Keeping this out
/// of the macOS host makes it testable and reusable by future front ends.
/// </summary>
public static class TimetableFormatter
{
    public static string FormatDay(
        DateOnly date,
        IReadOnlyList<Lesson> lessons,
        IReadOnlyList<SchoolEvent>? events = null,
        IReadOnlyList<ClassAbsence>? absences = null)
    {
        var builder = new StringBuilder();
        builder.AppendLine(date.ToString("dddd, d. MMMM yyyy", CultureInfo.CurrentCulture));

        var occurrences = OccurrencesOn(events, date);
        var absence = (absences ?? [])
            .FirstOrDefault(candidate => candidate.Date == date);

        if (absence is not null)
        {
            builder.AppendLine();
            builder.AppendLine(absence.Coverage == AbsenceCoverage.FullDay
                ? "No learning — full-day class absence"
                : "Partial class absence — " + FormatCanceledRange(absence));
        }

        if (lessons.Count == 0)
        {
            builder.AppendLine();
            builder.AppendLine("No lessons.");
        }
        else
        {
            foreach (var lesson in lessons.OrderBy(l => l.PeriodNumber).ThenBy(l => l.StartsAt))
            {
                AppendLesson(builder, lesson);
            }
        }

        if (occurrences.Count <= 0) return builder.ToString().TrimEnd();
        builder.AppendLine();
        builder.AppendLine("Events");
        foreach (var occurrence in occurrences)
        {
            AppendEvent(builder, occurrence);
        }

        return builder.ToString().TrimEnd();
    }

    public static string FormatWeek(
        DateOnly anchor,
        IReadOnlyList<Lesson> lessons,
        IReadOnlyList<SchoolEvent>? events = null,
        IReadOnlyList<ClassAbsence>? absences = null)
    {
        var monday = StartOfWeek(anchor);
        var builder = new StringBuilder();

        for (var offset = 0; offset < 7; offset++)
        {
            var date = monday.AddDays(offset);
            var dayLessons = lessons
                .Where(l => l.Date == date)
                .OrderBy(l => l.PeriodNumber)
                .ThenBy(l => l.StartsAt)
                .ToArray();
            var dayEvents = OccurrencesOn(events, date);
            var absence = (absences ?? [])
                .FirstOrDefault(candidate => candidate.Date == date);

            if (dayLessons.Length == 0 && dayEvents.Count == 0 && absence is null &&
                date < DateOnly.FromDateTime(DateTime.Today))
            {
                continue;
            }

            if (builder.Length > 0)
            {
                builder.AppendLine();
            }

            builder.AppendLine(date.ToString("dddd, d. M. yyyy", CultureInfo.CurrentCulture));

            if (absence is not null)
            {
                builder.AppendLine(absence.Coverage == AbsenceCoverage.FullDay
                    ? "  No learning — full-day class absence"
                    : "  Partial class absence — " + FormatCanceledRange(absence));
            }

            if (dayLessons.Length == 0)
            {
                builder.AppendLine("  No lessons.");
            }
            else
            {
                foreach (var lesson in dayLessons)
                {
                    AppendLesson(builder, lesson);
                }
            }

            if (dayEvents.Count > 0)
            {
                builder.AppendLine();
                builder.AppendLine("  Events");
                foreach (var occurrence in dayEvents)
                {
                    AppendEvent(builder, occurrence);
                }
            }
        }

        return builder.ToString().TrimEnd();
    }

    public static string FormatSyncHistory(IReadOnlyList<SyncRun> runs)
    {
        if (runs.Count == 0)
        {
            return "No synchronizations yet.";
        }

        var builder = new StringBuilder();
        foreach (var run in runs)
        {
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"{run.CompletedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}  {run.Outcome,-18}  {run.Trigger,-10}  " +
                $"lessons +{run.LessonsAdded}/~{run.LessonsUpdated}/-{run.LessonsRemoved}  " +
                $"calendar +{run.CalendarAdded}/~{run.CalendarUpdated}/-{run.CalendarRemoved}  {run.DurationMs} ms");
            if (!string.IsNullOrWhiteSpace(run.Message))
            {
                builder.AppendLine($"    {run.Message}");
            }
        }

        return builder.ToString().TrimEnd();
    }

    public static DateOnly StartOfWeek(DateOnly date)
    {
        var diff = ((int)date.DayOfWeek + 6) % 7;
        return date.AddDays(-diff);
    }

    private static void AppendLesson(StringBuilder builder, Lesson lesson)
    {
        var period = lesson.PeriodNumber.ToString(CultureInfo.InvariantCulture);
        var time = $"{lesson.StartsAt.ToLocalTime():HH:mm}-{lesson.EndsAt.ToLocalTime():HH:mm}";
        var subject = lesson.DisplaySubject;
        var room = lesson.RoomAbbrev ?? lesson.Room ?? "";
        var teacher = lesson.TeacherAbbrev ?? lesson.Teacher ?? "";

        builder.AppendLine($"{period,2}. {time}  {subject,-8} {room,-6} {teacher}");

        var flags = new List<string>();
        if (lesson.ChangeType != LessonChangeType.None)
        {
            flags.Add(lesson.ChangeType.ToString());
        }

        if (lesson.IsCanceled)
        {
            flags.Add("CANCELLED");
        }

        if (flags.Count > 0)
        {
            builder.AppendLine($"      [{string.Join(", ", flags)}] {lesson.ChangeDescription}".TrimEnd());
        }

        if (!string.IsNullOrWhiteSpace(lesson.Theme))
        {
            builder.AppendLine($"      Topic: {lesson.Theme}");
        }
    }

    private static string FormatCanceledRange(ClassAbsence absence)
    {
        var first = absence.CanceledLessons.Min(lesson => lesson.PeriodNumber);
        var last = absence.CanceledLessons.Max(lesson => lesson.PeriodNumber);
        var periodRange = first == last
            ? $"period {first}"
            : $"periods {first}–{last}";

        return string.IsNullOrWhiteSpace(absence.Description)
            ? periodRange
            : $"{periodRange} — {absence.Description}";
    }

    private static IReadOnlyList<EventOccurrence> OccurrencesOn(
        IReadOnlyList<SchoolEvent>? events,
        DateOnly date) =>
    [
        .. (events ?? [])
        .SelectMany(schoolEvent => schoolEvent.TimesOn(date)
            .Select(time => new EventOccurrence(schoolEvent, time)))
        .OrderBy(occurrence => occurrence.Time.WholeDay ? 0 : 1)
        .ThenBy(occurrence => occurrence.Time.StartsAt)
    ];

    private static void AppendEvent(StringBuilder builder, EventOccurrence occurrence)
    {
        var time = occurrence.Time.WholeDay
            ? "All day"
            : $"{occurrence.Time.StartsAt.ToLocalTime():HH:mm}-{occurrence.Time.EndsAt.ToLocalTime():HH:mm}";
        var type = string.IsNullOrWhiteSpace(occurrence.Event.TypeLabel)
            ? string.Empty
            : $" · {occurrence.Event.TypeLabel}";

        builder.AppendLine($"  {time,-10} {occurrence.Event.Title}{type}");

        var details = new List<string>();
        if (!string.IsNullOrWhiteSpace(occurrence.Event.Location))
        {
            details.Add(occurrence.Event.Location);
        }

        if (!string.IsNullOrWhiteSpace(occurrence.Event.Description))
        {
            details.Add(occurrence.Event.Description);
        }
        else if (!string.IsNullOrWhiteSpace(occurrence.Event.Note))
        {
            details.Add(occurrence.Event.Note);
        }

        if (details.Count > 0)
        {
            builder.AppendLine($"             {string.Join(" · ", details)}");
        }
    }

    private readonly record struct EventOccurrence(SchoolEvent Event, SchoolEventTime Time);
}
