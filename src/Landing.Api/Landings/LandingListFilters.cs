using System.Linq.Expressions;

namespace Landing.Api.Landings;

internal sealed record ListFilters(string? Status, string? Type, string Sort);

/// <summary>The status, type and sort parameters of the partner's landing list.</summary>
internal static class LandingListFilters
{
    public static readonly string[] Statuses = ["draft", "published", "changed"];
    public static readonly string[] Types = ["event", "school", "group", "course"];
    public static readonly string[] Sorts = ["slug", "updated"];

    /// <summary>
    /// A missing or empty value means "not set": no status or type filter, and the default sort by slug.
    /// A value outside the lists is reported against the name of its parameter.
    /// </summary>
    public static ListFilters Parse(string? status, string? type, string? sort, Dictionary<string, string[]> errors) =>
        new(OneOf(status, "status", Statuses, errors), OneOf(type, "type", Types, errors),
            OneOf(sort, "sort", Sorts, errors) ?? "slug");

    private static string? OneOf(string? value, string name, string[] allowed, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrEmpty(value)) return null;
        if (allowed.Contains(value, StringComparer.Ordinal)) return value;
        errors[name] = [$"{name} must be one of: {string.Join(", ", allowed)}."];
        return null;
    }

    /// <summary>
    /// draft: nothing is published. published: the active revision is the draft revision.
    /// changed: the active revision is older than the draft, so the draft has unpublished edits.
    /// </summary>
    public static Expression<Func<LandingPage, bool>> StatusPredicate(string status)
    {
        if (status == "draft") return p => p.PublishedRevision == null;
        if (status == "published") return p => p.PublishedRevision == p.Revision;
        if (status == "changed") return p => p.PublishedRevision != null && p.PublishedRevision < p.Revision;
        throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown status.");
    }

    /// <summary>
    /// slug: by slug. updated: the most recently saved first, pages without a date last, equal dates by slug.
    /// Slug is unique, so both orders are total and pages never overlap.
    /// </summary>
    public static IOrderedQueryable<LandingPage> Order(IQueryable<LandingPage> pages, string sort) =>
        sort == "updated"
            ? pages.OrderBy(p => p.UpdatedAt == null).ThenByDescending(p => p.UpdatedAt).ThenBy(p => p.Slug)
            : pages.OrderBy(p => p.Slug);
}
