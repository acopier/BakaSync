using BakaSync.Core.Models;

namespace BakaSync.Core.Sync;

public static class TimetableMerge
{
    /// <summary>
    /// Fills gaps in the "actual" timetable with permanent lessons for dates and
    /// hours that the actual response omitted. Existing actual atoms always win.
    /// </summary>
    public static TimetableSnapshot FillMissing(
        TimetableSnapshot actual,
        TimetableSnapshot permanent,
        DateOnly from,
        DateOnly to)
    {
        var days = actual.Days.ToDictionary(d => d.Date);
        var hours = actual.Hours.ToDictionary(h => h.Id);

        foreach (var hour in permanent.Hours)
        {
            hours.TryAdd(hour.Id, hour);
        }

        foreach (var day in permanent.Days)
        {
            if (day.Date < from || day.Date > to)
            {
                continue;
            }

            if (!days.TryGetValue(day.Date, out var existing))
            {
                days[day.Date] = day with { Atoms = day.Atoms.ToArray() };
                continue;
            }

            var existingHours = existing.Atoms.Select(a => a.HourId).ToHashSet();
            var extra = day.Atoms.Where(a => !existingHours.Contains(a.HourId)).ToArray();
            if (extra.Length > 0)
            {
                days[day.Date] = existing with
                {
                    Atoms = existing.Atoms.Concat(extra).OrderBy(a => a.HourId).ToArray()
                };
            }
        }

        return actual with
        {
            Days = days.Values.OrderBy(d => d.Date).ToArray(),
            Hours = hours.Values.OrderBy(h => h.Id).ToArray()
        };
    }
}
