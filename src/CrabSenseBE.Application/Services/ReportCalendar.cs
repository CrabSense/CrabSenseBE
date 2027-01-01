namespace CrabSenseBE.Application.Services;

/// <summary>Report dates are calendar labels. Preserve the UTC default for existing API clients.</summary>
internal readonly record struct ReportCalendar(bool FarmCalendar)
{
    private int Offset => FarmCalendar ? 7 : 0;
    public DateTime Day(DateTime utc) => utc.AddHours(Offset).Date;
    public DateTime Start(DateTime day) => DateTime.SpecifyKind(day.Date, DateTimeKind.Utc).AddHours(-Offset);
    public (DateTime? Start, DateTime? End) Bounds(DateTime? from, DateTime? to) =>
        (from is DateTime f ? Start(f) : null, to is DateTime t ? Start(t).AddDays(1) : null);
}
