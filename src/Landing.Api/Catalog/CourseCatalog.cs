namespace Landing.Api.Catalog;

public sealed record CourseItem(string ExternalId, string Title);
public sealed record CourseSearchResponse(IReadOnlyList<CourseItem> Items);
public sealed record CourseResolveRequest(IReadOnlyList<string> ExternalIds);
public sealed record CourseResolveResponse(IReadOnlyList<CourseItem> Items, IReadOnlyList<string> UnavailableIds);

internal interface ICourseCatalog
{
    Task<IReadOnlyList<CourseItem>> SearchAsync(string partnerId, string query, int limit, CancellationToken ct);

    /// <summary>
    /// The courses of the partner whose IDs are in the list, found by ID and not by scanning the catalog. An ID that does
    /// not exist and an ID of another partner are both simply absent from the result: the catalog never tells which it was.
    /// </summary>
    Task<IReadOnlyList<CourseItem>> FindAsync(string partnerId, IReadOnlyCollection<string> externalIds, CancellationToken ct);
}
