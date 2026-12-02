using System.Globalization;
using System.Security.Claims;

namespace Landing.Api.Catalog;

internal static class CatalogRoutes
{
    private const int DefaultLimit = 20;
    private const int MaxLimit = 100;

    public static void MapCatalogRoutes(this WebApplication app)
    {
        app.MapGet("/api/catalog/courses", Search).RequireAuthorization("partner").WithTags("Catalog")
            .Produces<CourseSearchResponse>().ProducesValidationProblem().Produces(401).Produces(403);
    }

    private static async Task<IResult> Search(ClaimsPrincipal user, ICourseCatalog catalog, HttpContext context,
        CancellationToken ct, string? q = null, string? limit = null)
    {
        context.Response.Headers.CacheControl = "private, no-store";
        var resultLimit = DefaultLimit;
        if (limit is not null &&
            (!int.TryParse(limit, NumberStyles.None, CultureInfo.InvariantCulture, out resultLimit) ||
             resultLimit is < 1 or > MaxLimit))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["limit"] = [$"limit must be an integer between 1 and {MaxLimit}."]
            });
        }

        var items = await catalog.SearchAsync(user.FindFirstValue("partner_id")!, q?.Trim() ?? "", resultLimit, ct);
        return Results.Ok(new CourseSearchResponse(items));
    }
}
