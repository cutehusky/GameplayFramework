using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Service.Shared;

// One page of a list. NextCursor is null on the last page; pass it back unchanged to get the next one.
public sealed record Page<T>(List<T> Items, string? NextCursor)
{
    public Page<TOut> Map<TOut>(Func<T, TOut> map) => new(Items.Select(map).ToList(), NextCursor);
}

// Keyset (cursor) pagination shared by every list API.
//
// A cursor is opaque to clients: base64url of a JSON array holding the sort key of the last item returned
// (for example [createdAtTicks, id]). Queries order by a unique key and fetch limit + 1 rows: the extra row
// only says whether another page exists. Unlike offsets, rows added or removed meanwhile never make a page
// skip or repeat items.
public static class Paging
{
    public const int DefaultLimit = 20;
    public const int MaxLimit = 100;

    // null, 0 or negative means DefaultLimit; larger than MaxLimit is capped.
    public static int ClampLimit(int? limit) =>
        limit is null or <= 0 ? DefaultLimit : Math.Min(limit.Value, MaxLimit);

    // rows: the query result fetched with Take(limit + 1).
    public static Page<T> ToPage<T>(List<T> rows, int limit, Func<T, string> cursorOf)
    {
        if (rows.Count <= limit)
            return new Page<T>(rows, null);
        rows.RemoveRange(limit, rows.Count - limit);
        return new Page<T>(rows, cursorOf(rows[^1]));
    }

    public static string Encode(params object[] keys)
    {
        var parts = keys.Select(key => key switch
        {
            DateTime time => time.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture),
            Guid id => id.ToString("N"),
            int number => number.ToString(CultureInfo.InvariantCulture),
            string text => text,
            _ => throw new ArgumentException($"Unsupported cursor key type {key.GetType()}."),
        }).ToArray();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(parts);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    // Null when cursor is null or empty (first page). Throws 400 when it is malformed or has another shape.
    public static CursorReader? Decode(string? cursor, int keyCount)
    {
        if (string.IsNullOrEmpty(cursor))
            return null;
        try
        {
            var base64 = cursor.Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');
            var parts = JsonSerializer.Deserialize<string[]>(Encoding.UTF8.GetString(Convert.FromBase64String(base64)));
            if (parts is null || parts.Length != keyCount || parts.Any(part => part is null))
                throw Invalid();
            return new CursorReader(parts);
        }
        catch (Exception exception) when (exception is FormatException or JsonException)
        {
            throw Invalid();
        }
    }

    // For lists with several sort orders: the sort's name is stored first, so a cursor from another sort order
    // is refused (400) instead of returning a wrong page. keys are the sort key of the last item, as for Encode.
    public static string EncodeSorted<TSort>(TSort sort, params object[] keys) where TSort : struct, Enum =>
        Encode([sort.ToString(), ..keys]);

    // Like Decode; the reader's indexes start after the sort name.
    public static CursorReader? DecodeSorted<TSort>(string? cursor, TSort sort, int keyCount)
        where TSort : struct, Enum
    {
        var reader = Decode(cursor, keyCount + 1);
        if (reader is null)
            return null;
        if (reader.String(0) != sort.ToString())
            throw new ServiceException(400, "This cursor belongs to another sort order. Start again without a cursor.");
        return reader.Skip(1);
    }

    internal static ServiceException Invalid() => new(400, "Invalid cursor.");

    public sealed class CursorReader(string[] parts, int offset = 0)
    {
        public CursorReader Skip(int count) => new(parts, offset + count);

        public string String(int index) => parts[offset + index];

        public Guid Guid(int index) =>
            System.Guid.TryParseExact(parts[offset + index], "N", out var id) ? id : throw Invalid();

        public int Int(int index) =>
            int.TryParse(parts[offset + index], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? value
                : throw Invalid();

        public DateTime Time(int index) =>
            long.TryParse(parts[offset + index], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks)
            && ticks >= DateTime.MinValue.Ticks && ticks <= DateTime.MaxValue.Ticks
                ? new DateTime(ticks, DateTimeKind.Utc)
                : throw Invalid();
    }
}

// The sort orders a list endpoint accepts (?sort= in REST, sort in gRPC), parsed case-insensitively.
// The enum's first value is the default.
public static class SortOrder
{
    public static TSort Parse<TSort>(string? value) where TSort : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(value))
            return default;
        if (Enum.TryParse<TSort>(value.Trim(), ignoreCase: true, out var sort) && Enum.IsDefined(sort)
            && !int.TryParse(value, out _))
            return sort;
        throw new ServiceException(400,
            $"sort must be one of: {string.Join(", ", Enum.GetNames<TSort>().Select(name => name.ToLowerInvariant()))}.");
    }
}
