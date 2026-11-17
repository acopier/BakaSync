using BakaSync.Core.Models;
using BakaSync.Core.Sync;

namespace BakaSync.Core.Tests;

public sealed class LessonNormalizerTests
{
    private readonly LessonNormalizer _normalizer = new();
    private readonly Account _account = TestData.Account();
    private static readonly DateOnly Date = new(2026, 11, 17);
    private static readonly DateTimeOffset Seen = new(2026, 11, 17, 6, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ProducesAbsoluteTimesUsingTheSchoolOffset()
    {
        var lessons = _normalizer.Normalize(
            _account,
            TestData.Snapshot(Date, TimeSpan.FromHours(1)),
            [],
            Seen);

        Assert.Equal(2, lessons.Count);
        var first = lessons[0];
        Assert.Equal(Date, first.Date);
        Assert.Equal(1, first.PeriodNumber);
        Assert.Equal(new DateTimeOffset(2026, 11, 17, 8, 0, 0, TimeSpan.FromHours(1)), first.StartsAt);
        Assert.Equal(new DateTimeOffset(2026, 11, 17, 8, 45, 0, TimeSpan.FromHours(1)), first.EndsAt);
        Assert.Equal("M", first.SubjectAbbrev);
        Assert.Equal("101", first.RoomAbbrev);
        Assert.Equal(LessonChangeType.None, first.ChangeType);
    }

    [Fact]
    public void MarksCanceledLessons()
    {
        var lessons = _normalizer.Normalize(
            _account,
            TestData.Snapshot(Date, TimeSpan.FromHours(1), canceled: true),
            [],
            Seen);

        Assert.True(lessons[0].IsCanceled);
        Assert.Equal(LessonChangeType.Canceled, lessons[0].ChangeType);
        Assert.Equal("Absence", lessons[0].ChangeDescription);
    }

    [Fact]
    public void AnnotatesUnchangedLessonsFromTheSubstitutionsFeed()
    {
        var lessons = _normalizer.Normalize(
            _account,
            TestData.Snapshot(Date, TimeSpan.FromHours(1)),
            [
                new Substitution
                {
                    Date = Date,
                    FirstPeriod = 1,
                    Hours = "1. hod",
                    ChangeType = "Substitution",
                    Description = "Suplování"
                }
            ],
            Seen);

        var first = lessons.Single(l => l.PeriodNumber == 1);
        Assert.Equal(LessonChangeType.Substitution, first.ChangeType);
        Assert.Equal("Suplování", first.ChangeDescription);
    }

    [Fact]
    public void LessonKeysAreDeterministicAndUnique()
    {
        var first = _normalizer.Normalize(_account, TestData.Snapshot(Date, TimeSpan.FromHours(1)), [], Seen);
        var second = _normalizer.Normalize(_account, TestData.Snapshot(Date, TimeSpan.FromHours(1)), [], Seen);

        Assert.Equal(
            first.Select(l => l.LessonKey).OrderBy(x => x, StringComparer.Ordinal),
            second.Select(l => l.LessonKey).OrderBy(x => x, StringComparer.Ordinal));
        Assert.Equal(2, first.Select(l => l.LessonKey).Distinct().Count());
        Assert.All(first, l => Assert.Equal(Seen, l.LastSeenAtUtc));
    }

    [Fact]
    public void IgnoresNonWorkDays()
    {
        var snapshot = TestData.Snapshot(Date, TimeSpan.FromHours(1)) with
        {
            Days =
            [
                new TimetableDay
                {
                    Date = Date,
                    DayType = "Holiday",
                    Atoms = TestData.Snapshot(Date, TimeSpan.FromHours(1)).Days[0].Atoms
                }
            ]
        };

        var lessons = _normalizer.Normalize(_account, snapshot, [], Seen);

        Assert.Empty(lessons);
    }

    [Fact]
    public void DeduplicatesAtomsWithTheSameIdentity()
    {
        var snapshot = TestData.Snapshot(Date, TimeSpan.FromHours(1));
        var day = snapshot.Days[0];
        var duplicated = snapshot with
        {
            Days = [day with { Atoms = [.. day.Atoms, day.Atoms[0]] }]
        };

        var lessons = _normalizer.Normalize(_account, duplicated, [], Seen);

        Assert.Equal(2, lessons.Count);
    }
}
