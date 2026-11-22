using BakaSync.Core.Models;
using BakaSync.Core.Sync;
using Microsoft.Extensions.Logging.Abstractions;

namespace BakaSync.Core.Tests;

public sealed class CalendarReconcilerTests
{
    private static readonly DateOnly Date = new(2026, 11, 17);
    private static readonly DateTimeOffset Seen = new(2026, 11, 17, 6, 0, 0, TimeSpan.Zero);

    private readonly FakeCalendarService _calendar = new();
    private readonly InMemoryCalendarMappingStore _mappings = new();
    private readonly ManualTimeProvider _time = new();
    private readonly Account _account = TestData.Account();

    private AppSettings EnabledSettings(string calendarId = "cal-1") => new()
    {
        CalendarSyncEnabled = true,
        CalendarId = calendarId
    };

    [Fact]
    public async Task SkipsWhenCalendarSynchronizationIsDisabled()
    {
        var result = await Reconciler().ReconcileAsync(
            _account, [Lesson()], new AppSettings(), CancellationToken.None);

        Assert.Contains("disabled", result.Message);
        Assert.Empty(_calendar.Upserts);
    }

    [Fact]
    public async Task SkipsWhenNoCalendarIsSelected()
    {
        var result = await Reconciler().ReconcileAsync(
            _account,
            [Lesson()],
            new AppSettings { CalendarSyncEnabled = true },
            CancellationToken.None);

        Assert.Contains("calendar", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(_calendar.Upserts);
    }

    [Fact]
    public async Task SyncsMyEventsAndClassAbsencesAsManagedCalendarMarkers()
    {
        var settings = EnabledSettings() with
        {
            SyncMyEventsToCalendar = true,
            ShowClassAbsenceInCalendar = true,
            IncludeCanceledInCalendar = false
        };
        var date = Date;
        var schoolEvent = new SchoolEvent
        {
            Id = "event-1",
            Title = "School trip",
            Description = "All day",
            Times =
            [
                new SchoolEventTime
                {
                    WholeDay = true,
                    StartsAt = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(1)),
                    EndsAt = new DateTimeOffset(date.ToDateTime(new TimeOnly(23, 59)), TimeSpan.FromHours(1))
                }
            ]
        };
        var absence = new ClassAbsence
        {
            Date = date,
            Coverage = AbsenceCoverage.Partial,
            CanceledLessons = [Lesson()],
            Description = "Obecná absence třídy"
        };

        var result = await Reconciler().ReconcileAsync(
            _account,
            [],
            settings,
            CancellationToken.None,
            [schoolEvent],
            [absence]);

        Assert.Equal(2, result.Added);
        Assert.Equal(2, _calendar.Upserts.Count);
        Assert.Contains(_calendar.Upserts, write => write.Title == "School trip");
        Assert.Contains(_calendar.Upserts, write => write.Title == "PARTIAL ABSENCE · Class absence");
        Assert.Contains(_calendar.Upserts, write => write is { Title: "School trip", IsAllDay: true });
        Assert.Contains(_calendar.Upserts,
            write => write is { Title: "PARTIAL ABSENCE · Class absence", IsAllDay: false });
        Assert.All(_calendar.Upserts, write => Assert.Contains("BakaSyncId:", write.Notes));
    }

    [Fact]
    public async Task SyncsMultiDayAllDayEventAsOneCalendarEvent()
    {
        var settings = EnabledSettings() with
        {
            SyncMyEventsToCalendar = true,
            IncludeCanceledInCalendar = false
        };
        var schoolEvent = new SchoolEvent
        {
            Id = "hackweek",
            Title = "Hackweek",
            Times =
            [
                .. Enumerable.Range(0, 5).Select(offset =>
                {
                    var date = new DateOnly(2027, 1, 4).AddDays(offset);
                    return new SchoolEventTime
                    {
                        WholeDay = true,
                        StartsAt = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(1)),
                        EndsAt = new DateTimeOffset(date.ToDateTime(new TimeOnly(23, 59)), TimeSpan.FromHours(1))
                    };
                })
            ]
        };

        var result = await Reconciler().ReconcileAsync(
            _account,
            [],
            settings,
            CancellationToken.None,
            [schoolEvent]);

        Assert.Equal(1, result.Added);
        var calendarEvent = Assert.Single(_calendar.Upserts);
        Assert.Equal("Hackweek", calendarEvent.Title);
        Assert.True(calendarEvent.IsAllDay);
        Assert.Equal(new DateOnly(2027, 1, 4), DateOnly.FromDateTime(calendarEvent.StartsAt.DateTime));
        Assert.Equal(new DateOnly(2027, 1, 8), DateOnly.FromDateTime(calendarEvent.EndsAt.DateTime));
        Assert.DoesNotContain("hackweek:20270104", calendarEvent.MappingKey, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RequestsAccessWhenPermissionIsUndetermined()
    {
        _calendar.Permission = CalendarPermission.NotDetermined;
        _calendar.PermissionAfterRequest = CalendarPermission.Authorized;

        var result = await Reconciler().ReconcileAsync(
            _account, [Lesson()], EnabledSettings(), CancellationToken.None);

        Assert.Equal(1, _calendar.RequestAccessCalls);
        Assert.Equal(1, result.Added);
    }

    [Fact]
    public async Task SkipsWhenPermissionIsDenied()
    {
        _calendar.Permission = CalendarPermission.Denied;

        var result = await Reconciler().ReconcileAsync(
            _account, [Lesson()], EnabledSettings(), CancellationToken.None);

        Assert.Contains("not granted", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, _calendar.RequestAccessCalls);
        Assert.Empty(_calendar.Upserts);
    }

    [Fact]
    public async Task AddsEventsOnceAndSkipsThemOnTheNextRun()
    {
        var lessons = new[] { Lesson(), Lesson("20261117-4-f", period: 2, room: "202") };

        var first = await Reconciler().ReconcileAsync(
            _account, lessons, EnabledSettings(), CancellationToken.None);
        var second = await Reconciler().ReconcileAsync(
            _account, lessons, EnabledSettings(), CancellationToken.None);

        Assert.Equal(2, first.Added);
        Assert.Equal(2, second.Skipped);
        Assert.Equal(0, second.Added);
        Assert.Equal(2, _calendar.Upserts.Count);
        Assert.Equal(2, _mappings.Mappings.Count);
    }

    [Fact]
    public async Task UpdatesAnExistingEventWhenTheLessonChanges()
    {
        var reconciler = Reconciler();
        await reconciler.ReconcileAsync(_account, [Lesson()], EnabledSettings(), CancellationToken.None);

        var updatedLesson = Lesson() with { Room = "Room 202", RoomAbbrev = "202" };
        var result = await reconciler.ReconcileAsync(
            _account, [updatedLesson], EnabledSettings(), CancellationToken.None);

        Assert.Equal(1, result.Updated);
        Assert.Equal(0, result.Added);
        Assert.Equal(2, _calendar.Upserts.Count);
        Assert.Equal("202", _calendar.Upserts[^1].Title.Split('·')[^1].Trim());
        Assert.Equal("evt-1", _mappings.Mappings.Values.Single().EventId);
    }

    [Fact]
    public async Task DeletesEventsAndMappingsForLessonsThatNoLongerExist()
    {
        var reconciler = Reconciler();
        await reconciler.ReconcileAsync(
            _account,
            [Lesson("one"), Lesson("two", period: 2)],
            EnabledSettings(),
            CancellationToken.None);

        var result = await reconciler.ReconcileAsync(
            _account, [Lesson("one")], EnabledSettings(), CancellationToken.None);

        Assert.Equal(1, result.Removed);
        Assert.Single(_calendar.Deletes);
        Assert.Single(_mappings.Mappings);
        Assert.Contains("one", _mappings.Mappings.Keys.Single());
    }

    [Fact]
    public async Task KeepsMappingsWhenRemovingAnEventFails()
    {
        var reconciler = Reconciler();
        await reconciler.ReconcileAsync(
            _account,
            [Lesson("one"), Lesson("two", period: 2)],
            EnabledSettings(),
            CancellationToken.None);

        _calendar.FailDeletes = true;
        var result = await reconciler.ReconcileAsync(
            _account, [Lesson("one")], EnabledSettings(), CancellationToken.None);

        Assert.Equal(0, result.Removed);
        Assert.Equal(2, _mappings.Mappings.Count);
        Assert.Contains("calendar operation", result.Message);
    }

    [Fact]
    public async Task MovesEventsWhenTheDestinationCalendarChanges()
    {
        var reconciler = Reconciler();
        await reconciler.ReconcileAsync(_account, [Lesson()], EnabledSettings(), CancellationToken.None);

        var result = await reconciler.ReconcileAsync(
            _account, [Lesson()], EnabledSettings("cal-2"), CancellationToken.None);

        Assert.Equal(1, result.Updated);
        Assert.Single(_calendar.Deletes);
        Assert.Equal("cal-2", _mappings.Mappings.Values.Single().CalendarId);
        Assert.Equal(2, _calendar.Upserts.Count);
    }

    [Fact]
    public async Task ExcludesCanceledLessonsWhenConfigured()
    {
        var settings = EnabledSettings() with { IncludeCanceledInCalendar = false };

        var result = await Reconciler().ReconcileAsync(
            _account,
            [Lesson(change: LessonChangeType.Canceled)],
            settings,
            CancellationToken.None);

        Assert.Equal(0, result.Added);
        Assert.Empty(_calendar.Upserts);
        Assert.Empty(_mappings.Mappings);
    }

    [Fact]
    public async Task MarksCanceledLessonsInTheEventTitle()
    {
        var result = await Reconciler().ReconcileAsync(
            _account,
            [Lesson(change: LessonChangeType.Canceled)],
            EnabledSettings(),
            CancellationToken.None);

        Assert.Equal(1, result.Added);
        Assert.StartsWith("CANCELLED", _calendar.Upserts.Single().Title);
        Assert.True(_calendar.Upserts.Single().IsCanceled);
    }

    [Fact]
    public async Task WritesTheManagedMarkerIntoEventNotes()
    {
        await Reconciler().ReconcileAsync(_account, [Lesson()], EnabledSettings(), CancellationToken.None);

        var mappingKey = LessonKeys.CreateMappingKey(_account.Id, Lesson().LessonKey);
        Assert.Contains($"BakaSyncId: {mappingKey}", _calendar.Upserts.Single().Notes);
    }

    [Fact]
    public async Task ReportsCalendarWriteFailuresWithoutAbortingTheReconciliation()
    {
        _calendar.FailUpserts = true;

        var result = await Reconciler().ReconcileAsync(
            _account, [Lesson("one"), Lesson("two", period: 2)], EnabledSettings(), CancellationToken.None);

        Assert.Equal(0, result.Added);
        Assert.Contains("2 calendar operation", result.Message);
        Assert.Empty(_mappings.Mappings);
    }

    private CalendarReconciler Reconciler() => new(
        _calendar,
        _mappings,
        _time,
        NullLogger<CalendarReconciler>.Instance);

    private static Lesson Lesson(
        string key = "20261117-3-m",
        int period = 1,
        string room = "101",
        LessonChangeType change = LessonChangeType.None)
    {
        var hour = 7 + period;
        var startsAt = new DateTimeOffset(
            Date.ToDateTime(new TimeOnly(hour, 0)),
            TimeSpan.FromHours(1));

        return new Lesson
        {
            AccountId = "acct-1",
            LessonKey = key,
            Date = Date,
            HourId = 2 + period,
            PeriodNumber = period,
            StartsAt = startsAt,
            EndsAt = startsAt.AddMinutes(45),
            Subject = "Matematika",
            SubjectAbbrev = "M",
            Teacher = "Novák Jan",
            TeacherAbbrev = "No",
            Room = $"Room {room}",
            RoomAbbrev = room,
            Group = "X.A",
            ChangeType = change,
            ChangeDescription = change == LessonChangeType.Canceled ? "Absence" : null,
            RevisionHash = key,
            LastSeenAtUtc = Seen
        };
    }
}
