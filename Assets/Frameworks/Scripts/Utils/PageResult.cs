using System.Collections.Generic;
using Newtonsoft.Json;

namespace Frameworks.Scripts.Utils
{
    // One page of a backend list: { "items": [...], "nextCursor": "..." }.
    // Pass NextCursor back as the "cursor" query parameter for the next page; it is null on the last page.
    public sealed class PageResult<T>
    {
        public List<T> Items { get; set; } = new();
        public string NextCursor { get; set; }

        public bool HasMore => !string.IsNullOrEmpty(NextCursor);

        public static PageResult<T> Parse(string json) =>
            JsonConvert.DeserializeObject<PageResult<T>>(json) ?? new PageResult<T>();
    }

    public static class PageQuery
    {
        // Page size the backend uses when none is given; it allows at most 100.
        public const int DefaultLimit = 20;

        // Adds "cursor", "limit" and "sort" to query (created when null); limit 0 and a null sort leave the
        // server defaults. A cursor only works with the sort it was returned for.
        public static Dictionary<string, string> With(Dictionary<string, string> query, string cursor, int limit,
            string sort = null)
        {
            query ??= new Dictionary<string, string>();
            if (!string.IsNullOrEmpty(sort))
                query["sort"] = sort;
            if (!string.IsNullOrEmpty(cursor))
                query["cursor"] = cursor;
            if (limit > 0)
                query["limit"] = limit.ToString();
            return query;
        }
    }
}
