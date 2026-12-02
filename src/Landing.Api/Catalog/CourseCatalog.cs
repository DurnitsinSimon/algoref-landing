namespace Landing.Api.Catalog;

public sealed record CourseItem(string ExternalId, string Title);
public sealed record CourseSearchResponse(IReadOnlyList<CourseItem> Items);

internal interface ICourseCatalog
{
    Task<IReadOnlyList<CourseItem>> SearchAsync(string partnerId, string query, int limit, CancellationToken ct);
}
