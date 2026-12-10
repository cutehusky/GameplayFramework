namespace GrcpAPI;

// API timestamps are Unix milliseconds (UTC), as in the REST API.
internal static class Timestamps
{
    public static long UnixMs(DateTime value) =>
        new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
}
