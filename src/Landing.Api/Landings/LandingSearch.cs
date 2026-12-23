namespace Landing.Api.Landings;

internal static class LandingSearch
{
    /// <summary>
    /// The LIKE pattern for a literal, case-insensitive substring search, or null when there is nothing to search for:
    /// the query is trimmed, and an empty query keeps the list unfiltered. The characters that LIKE treats specially
    /// (<c>%</c>, <c>_</c> and the escape character <c>\</c>) are escaped, so they are searched literally.
    /// </summary>
    public static string? Pattern(string? query)
    {
        var text = query?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        return "%" + text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
    }
}
