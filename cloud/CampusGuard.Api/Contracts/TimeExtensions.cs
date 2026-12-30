namespace CampusGuard.Api.Contracts;

/// <summary>SQLite 读回的 DateTime Kind 可能为 Unspecified，输出前统一标成 UTC。</summary>
public static class TimeExtensions
{
    public static DateTime AsUtc(this DateTime value)
        => value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    public static DateTime? AsUtc(this DateTime? value) => value?.AsUtc();
}
