using System.Globalization;
using BakaSync.Core.Models;
using BakaSync.Core.Presentation;
using BakaSync.Core.Sync;

namespace BakaSync.Core.Tests;

public sealed class TimetableFormatterTests
{
    private static readonly DateOnly Date = new(2027, 3, 9);

    [Fact]
    public void FormatDayListsPeriodsTimesAndDetails()
    {
        var lessons = new[]
        {
            Lesson(1, 8, "M", "101", "No"),
            Lesson(2, 9, "F", "202", "Dv", LessonChangeType.Canceled, "Absence")
        };

        var text = TimetableFormatter.FormatDay(Date, lessons);

        Assert.Contains("1. ", text);
        Assert.Contains("M", text);
        Assert.Contains("101", text);
        Assert.Contains("No", text);
        Assert.Contains("2. ", text);
        Assert.Contains("[Canceled, CANCELLED] Absence", text);
    }

    [Fact]
    public void FormatDayHandlesEmptyDays()
    {
        var text = TimetableFormatter.FormatDay(Date, []);

        Assert.Contains("No lessons", text);
    }

    [Fact]
    public void FormatWeekGroupsLessonsByDay()
    {
        var monday = Date;
        var lessons = new[]
        {
            Lesson(1, 8, "M", "101", "No", date: monday),
            Lesson(1, 8, "F", "202", "Dv", date: monday.AddDays(2))
        };

        var text = TimetableFormatter.FormatWeek(monday, lessons);

        Assert.Contains("M", text);
        Assert.Contains("F", text);
        Assert.Contains("No lessons", text);
    }

    [Fact]
    public void FormatDayMarksFullDayClassAbsenceAsNoLearning()
    {
        var absence = new ClassAbsence
        {
            Date = Date,
            Coverage = AbsenceCoverage.FullDay,
            CanceledLessons =
            [
                Lesson(1, 8, "M", "101", "Canceled")
            ],
            Description = "Obecná absence třídy"
        };

        var text = TimetableFormatter.FormatDay(Date, [], null, [absence]);

        Assert.Contains("No learning — full-day class absence", text);
    }

    [Fact]
    public void FormatWeekMarksPartialClassAbsence()
    {
        var absence = new ClassAbsence
        {
            Date = Date,
            Coverage = AbsenceCoverage.Partial,
            CanceledLessons =
            [
                Lesson(1, 8, "M", "101", "Canceled"),
                Lesson(2, 8, "M", "101", "Canceled")
            ],
            Description = "Obecná absence třídy"
        };

        var text = TimetableFormatter.FormatWeek(Date, [], null, [absence]);

        Assert.Contains("Partial class absence", text);
        Assert.Contains("periods 1–2", text);
    }

    [Fact]
    public void FormatDayListsSchoolEventsAlongsideLessons()
    {
        var lessons = new[] { Lesson(1, 8, "M", "101", "No") };
        var schoolEvent = TestData.SchoolEvent(Date, title: "School trip", wholeDay: true);

        var text = TimetableFormatter.FormatDay(Date, lessons, [schoolEvent]);

        Assert.Contains("Events", text);
        Assert.Contains("All day", text);
        Assert.Contains("School trip", text);
        Assert.Contains("školní akce", text);
        Assert.Contains("Event description", text);
    }

    [Fact]
    public void FormatWeekIncludesEventOnlyDays()
    {
        var monday = Date;
        var schoolEvent = TestData.SchoolEvent(monday.AddDays(1), title: "School trip");

        var text = TimetableFormatter.FormatWeek(monday, [], [schoolEvent]);

        Assert.Contains("School trip", text);
        Assert.Contains("No lessons", text);
    }

    [Fact]
    public void TimetableMergeUsesPermanentOnlyForMissingDays()
    {
        var monday = new DateOnly(2026, 11, 23);
        var permanent = new TimetableSnapshot
        {
            Hours =
            [
                new TimetableHour { Id = 1, Caption = "1", BeginTime = "8:00", EndTime = "8:45" }
            ],
            Days =
            [
                new TimetableDay
                {
                    Date = monday,
                    DayType = "WorkDay",
                    Atoms =
                    [
                        new TimetableAtom { HourId = 1, SubjectAbbrev = "M" }
                    ]
                }
            ]
        };

        var merged = TimetableMerge.FillMissing(
            new TimetableSnapshot { Hours = [], Days = [] },
            permanent,
            monday,
            monday);

        Assert.Single(merged.Days);
        Assert.Equal("M", merged.Days[0].Atoms[0].SubjectAbbrev);
    }

    [Fact]
    public void TimetableMergeLetsActualExceptionReplacePermanentDay()
    {
        var monday = new DateOnly(2026, 11, 23);
        var permanent = new TimetableSnapshot
        {
            Hours =
            [
                new TimetableHour { Id = 1, Caption = "1", BeginTime = "8:00", EndTime = "8:45" }
            ],
            Days =
            [
                new TimetableDay
                {
                    Date = monday,
                    DayType = "WorkDay",
                    Atoms =
                    [
                        new TimetableAtom { HourId = 1, SubjectAbbrev = "M" }
                    ]
                }
            ]
        };
        var actual = new TimetableSnapshot
        {
            Hours = [],
            Days =
            [
                new TimetableDay
                {
                    Date = monday,
                    DayType = "DirectorDay",
                    Atoms = []
                }
            ]
        };

        var merged = TimetableMerge.FillMissing(actual, permanent, monday, monday);

        Assert.Single(merged.Days);
        Assert.Equal("DirectorDay", merged.Days[0].DayType);
        Assert.Empty(merged.Days[0].Atoms);
    }

    [Fact]
    public void SchoolYearRangeCoversSeptemberToJune()
    {
        var autumn = SchoolYear.RangeContaining(new DateOnly(2026, 11, 22));
        var spring = SchoolYear.RangeContaining(new DateOnly(2027, 3, 1));

        Assert.Equal(new DateOnly(2026, 9, 1), autumn.From);
        Assert.Equal(new DateOnly(2027, 6, 30), autumn.To);
        Assert.Equal(autumn, spring);
    }

    [Fact]
    public void AbsenceCalculatorDistinguishesFullAndPartialDays()
    {
        var fullCanceled = Lesson(1, 8, "M", "101", "Canceled") with
        {
            ChangeType = LessonChangeType.Canceled,
            ChangeDescription = "Obecná absence třídy"
        };

        var partialCanceled = Lesson(2, 8, "AJ", "102", "Canceled") with
        {
            Date = Date.AddDays(1),
            ChangeType = LessonChangeType.Canceled,
            ChangeDescription = "Obecná absence třídy"
        };
        var partialActive = Lesson(1, 8, "ČJ", "103", "No") with
        {
            Date = Date.AddDays(1)
        };

        var absences = AbsenceCalculator.Calculate(
            [fullCanceled, partialCanceled, partialActive]);

        Assert.Equal(2, absences.Count);
        Assert.Equal(AbsenceCoverage.FullDay, absences[0].Coverage);
        Assert.Equal(AbsenceCoverage.Partial, absences[1].Coverage);
        Assert.Single(absences[1].CanceledLessons);
    }

    [Fact]
    public void FormatSyncHistoryShowsCountsAndMessages()
    {
        var run = new SyncRun
        {
            AccountId = "acct-1",
            Trigger = SyncTrigger.Background,
            Outcome = SyncOutcome.PartialSuccess,
            Message = "The permanent timetable could not be loaded.",
            LessonsAdded = 3,
            LessonsUpdated = 1,
            LessonsRemoved = 2,
            CalendarAdded = 4,
            CalendarUpdated = 5,
            CalendarRemoved = 6,
            StartedAtUtc = new DateTimeOffset(2026, 11, 17, 6, 0, 0, TimeSpan.Zero),
            CompletedAtUtc = new DateTimeOffset(2026, 11, 17, 6, 0, 2, TimeSpan.Zero),
            DurationMs = 2000
        };

        var text = TimetableFormatter.FormatSyncHistory([run]);

        Assert.Contains("PartialSuccess", text);
        Assert.Contains("Background", text);
        Assert.Contains("+3/~1/-2", text);
        Assert.Contains("+4/~5/-6", text);
        Assert.Contains("2000 ms", text);
        Assert.Contains("permanent timetable", text);
    }

    [Fact]
    public void FormatSyncHistoryHandlesNoRuns()
    {
        Assert.Contains("No synchronizations", TimetableFormatter.FormatSyncHistory([]));
    }

    [Theory]
    [InlineData("2026-11-16", "2026-11-16")]
    [InlineData("2026-11-17", "2026-11-16")]
    [InlineData("2026-11-22", "2026-11-16")]
    public void StartOfWeekReturnsMonday(string input, string expected)
    {
        var date = DateOnly.Parse(input, CultureInfo.InvariantCulture);

        Assert.Equal(DateOnly.Parse(expected, CultureInfo.InvariantCulture), TimetableFormatter.StartOfWeek(date));
    }

    private static Lesson Lesson(
        int period,
        int hour,
        string subject,
        string room,
        string teacher,
        LessonChangeType change = LessonChangeType.None,
        string? description = null,
        DateOnly? date = null)
    {
        var day = date ?? Date;
        var startsAt = new DateTimeOffset(day.ToDateTime(new TimeOnly(7 + period, 0)));

        return new Lesson
        {
            AccountId = "acct-1",
            LessonKey = $"{day:yyyyMMdd}-{hour}-{subject}",
            Date = day,
            HourId = 2 + period,
            PeriodNumber = period,
            StartsAt = startsAt,
            EndsAt = startsAt.AddMinutes(45),
            Subject = subject,
            SubjectAbbrev = subject,
            Teacher = teacher,
            TeacherAbbrev = teacher,
            Room = room,
            RoomAbbrev = room,
            ChangeType = change,
            ChangeDescription = description,
            RevisionHash = $"{day:yyyyMMdd}-{period}",
            LastSeenAtUtc = DateTimeOffset.UtcNow
        };
    }
}
