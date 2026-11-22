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

            // A real day returned by the actual timetable is an exception and
            // wins completely, including cancellation, room change or no atoms.
            if (!days.ContainsKey(day.Date))
            {
                days[day.Date] = day with { Atoms = [.. day.Atoms] };
            }
        }

        return actual with
        {
            Days = [.. days.Values.OrderBy(d => d.Date)],
            Hours = [.. hours.Values.OrderBy(h => h.Id)]
        };
    }
}
