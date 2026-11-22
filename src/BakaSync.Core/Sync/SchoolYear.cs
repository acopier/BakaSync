namespace BakaSync.Core.Sync;

public static class SchoolYear
{
    public static (DateOnly From, DateOnly To) RangeContaining(DateOnly date)
    {
        var startYear = date.Month >= 9 ? date.Year : date.Year - 1;
        return (
            new DateOnly(startYear, 9, 1),
            new DateOnly(startYear + 1, 6, 30));
    }
}
