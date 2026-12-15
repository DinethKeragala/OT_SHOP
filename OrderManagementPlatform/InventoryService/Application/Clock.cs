namespace InventoryService.Application;

internal static class Clock
{
    /// <summary>UTC now truncated to microseconds (PostgreSQL timestamp precision), so responses match what is stored.</summary>
    public static DateTime UtcNowForDb(this TimeProvider clock)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
    }
}
