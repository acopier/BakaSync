using BakaSync.Core.Models;

namespace BakaSync.Core.Sync;

public static class AbsenceCalculator
{
    public static IReadOnlyList<ClassAbsence> Calculate(
        IReadOnlyList<Lesson> lessons,
        IReadOnlyList<TimetableDay>? days = null,
        bool includeFullDay = true,
        bool includePartial = true)
    {
        var result = new List<ClassAbsence>();
        foreach (var dateGroup in lessons
                     .Where(lesson => lesson.IsCanceled)
                     .GroupBy(lesson => lesson.Date)
                     .OrderBy(group => group.Key))
        {
            var canceled = dateGroup
                .OrderBy(lesson => lesson.PeriodNumber)
                .ThenBy(lesson => lesson.StartsAt)
                .ToArray();

            var active = lessons
                .Where(lesson => lesson.Date == dateGroup.Key && !lesson.IsCanceled)
                .ToArray();

            var day = days?.FirstOrDefault(candidate => candidate.Date == dateGroup.Key);
            var fullDay = active.Length == 0
                          || (!string.IsNullOrWhiteSpace(day?.DayType)
                              && !day.IsWorkDay);

            if (fullDay)
            {
                if (includeFullDay)
                {
                    result.Add(new ClassAbsence
                    {
                        Date = dateGroup.Key,
                        Coverage = AbsenceCoverage.FullDay,
                        CanceledLessons = canceled,
                        Description = canceled.FirstOrDefault()?.ChangeDescription
                    });
                }
            }
            else if (includePartial)
            {
                result.Add(new ClassAbsence
                {
                    Date = dateGroup.Key,
                    Coverage = AbsenceCoverage.Partial,
                    CanceledLessons = canceled,
                    Description = canceled
                        .Select(lesson => lesson.ChangeDescription)
                        .FirstOrDefault(description => !string.IsNullOrWhiteSpace(description))
                });
            }
        }

        return result;
    }
}
