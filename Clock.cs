namespace Pharmacy;

/// The app's clock in its timezone (Laravel `config('app.timezone')`, Asia/Kuala_Lumpur): timestamps are stored as
/// local wall-clock time, as Laravel stores them, and dates such as "today" and batch expiry are local dates.
public sealed class Clock(TimeProvider time)
{
    public static TimeZoneInfo Zone { get; set; } = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kuala_Lumpur");

    public DateTime Now => DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(time.GetUtcNow(), Zone).DateTime, DateTimeKind.Unspecified);

    public DateOnly Today => DateOnly.FromDateTime(Now);

    public static DateTime ToUtc(DateTime local) =>
        local.Kind == DateTimeKind.Utc ? local : TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Zone);

    public static DateTime ToLocal(DateTime utc) =>
        DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone), DateTimeKind.Unspecified);

    /// Start and end of a local day, for `whereDate` filters.
    public static (DateTime From, DateTime To) Day(DateOnly day) => (day.ToDateTime(TimeOnly.MinValue), day.AddDays(1).ToDateTime(TimeOnly.MinValue));
}
