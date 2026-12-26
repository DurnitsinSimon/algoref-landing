using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace Landing.Api.Catalog;

internal static class CatalogRoutes
{
    private const int DefaultLimit = 20;
    private const int MaxLimit = 100;

    public static void MapCatalogRoutes(this WebApplication app)
    {
        app.MapGet("/api/catalog/courses", Search).RequireAuthorization("partner").WithTags("Catalog")
            .Produces<CourseSearchResponse>().ProducesValidationProblem().Produces(401).Produces(403);
        app.MapPost("/api/catalog/courses/resolve", Resolve).RequireAuthorization("partner").WithTags("Catalog")
            .AddOpenApiOperationTransformer(async (operation, context, ct) =>
            {
                operation.RequestBody!.Content!["application/json"].Schema =
                    await context.GetOrCreateSchemaAsync(typeof(CourseResolveRequest), null, ct);
            })
            .Produces<CourseResolveResponse>().ProducesValidationProblem().Produces(401).Produces(403)
            .WithDescription("Restores the cards of saved courses. Body: { \"externalIds\": [\"demo-a-python\"] } with 1 to 100 non-empty IDs. " +
                "items holds externalId and title of every course available to the partner, in the order of first appearance and without repeats. " +
                "unavailableIds holds every other ID, foreign or unknown alike, with no title. The partner comes from authorization. " +
                "400 names externalIds for a missing, empty or too long array and for an empty or non-string entry.");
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

    private static async Task<IResult> Resolve(ClaimsPrincipal user, ICourseCatalog catalog, HttpContext context,
        CancellationToken ct, [FromBody] JsonElement body)
    {
        context.Response.Headers.CacheControl = "private, no-store";
        var (ids, error) = CourseResolution.ParseIds(body);
        if (ids is null)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["externalIds"] = [error!] });

        var found = await catalog.FindAsync(user.FindFirstValue("partner_id")!, ids, ct);
        return Results.Ok(CourseResolution.Build(ids, found));
    }
}
