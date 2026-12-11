using Service.Shared;

namespace RestfulAPI;

// Every list endpoint takes ?limit= (default 20, at most 100) and ?cursor=, and answers with one page:
// Items, and NextCursor to pass as ?cursor= for the next page (null on the last page). Cursors are opaque.
public sealed record PageView<T>(IReadOnlyList<T> Items, string? NextCursor);

internal static class PageViews
{
    public static PageView<TView> ToView<T, TView>(this Page<T> page, Func<T, TView> map) =>
        new(page.Items.Select(map).ToList(), page.NextCursor);
}
