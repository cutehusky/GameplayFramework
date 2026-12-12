namespace Service.Shared;

internal static class SearchText
{
    public const string VectorProperty = "SearchVector";
    public const string Configuration = "pg_catalog.simple";
    public const string VectorSql = "to_tsvector('" + Configuration + "', \"Name\" || ' ' || \"Id\"::text)";

    public static string ContainsPattern(string text) =>
        "%" + text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
}
