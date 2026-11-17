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
    public static string FormatDay(DateOnly date, IReadOnlyList<Lesson> lessons)
    {
        var builder = new StringBuilder();
        builder.AppendLine(date.ToString("dddd, d. MMMM yyyy", CultureInfo.CurrentCulture));

        if (lessons.Count == 0)
        {
            builder.AppendLine();
            builder.AppendLine("No lessons.");
            return builder.ToString();
        }

        foreach (var lesson in lessons.OrderBy(l => l.PeriodNumber).ThenBy(l => l.StartsAt))
        {
            AppendLesson(builder, lesson);
        }

        return builder.ToString().TrimEnd();
    }

    public static string FormatWeek(DateOnly anchor, IReadOnlyList<Lesson> lessons)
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

            if (dayLessons.Length == 0 && date < DateOnly.FromDateTime(DateTime.Today))
            {
                continue;
            }

            if (builder.Length > 0)
            {
                builder.AppendLine();
            }

            builder.AppendLine(date.ToString("dddd, d. M. yyyy", CultureInfo.CurrentCulture));
            if (dayLessons.Length == 0)
            {
                builder.AppendLine("  No lessons.");
                continue;
            }

            foreach (var lesson in dayLessons)
            {
                AppendLesson(builder, lesson);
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
}
