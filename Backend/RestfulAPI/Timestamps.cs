namespace RestfulAPI;

// API timestamps are Unix milliseconds (UTC).
internal static class Timestamps
{
    public static long UnixMs(DateTime value) =>
        new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

    public static long? UnixMs(DateTime? value) => value is { } v ? UnixMs(v) : null;
}
