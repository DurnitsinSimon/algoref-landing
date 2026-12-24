using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Landing.Api.Pricing;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Landing.Api.Landings;

internal static class LandingRoutes
{
    public static void MapLandingRoutes(this WebApplication app)
    {
        var editor = app.MapGroup("/api/landings").RequireAuthorization("partner").WithTags("Editor");
        editor.MapGet("", List).Produces<LandingList>()
            .WithDescription("Optional filters: status (draft, published or changed), type (event, school, group or course), " +
                "and q, a case-insensitive substring of the draft name or the slug. sort is slug (default) or updated: the most recently " +
                "saved first, pages without a date last, equal dates by slug. Without a filter every state is shown; an unknown value is 400 " +
                "with the parameter name. Surrounding spaces in q are ignored, " +
                "an empty q filters nothing, and % and _ are searched literally. The owner filter, the search, total and paging run in PostgreSQL; " +
                "total counts every match regardless of offset and limit.");
        editor.MapPost("", Create).Produces<DraftView>(201);
        editor.MapGet("/{id:guid}", GetDraft).Produces<DraftView>();
        editor.MapGet("/{id:guid}/preview", Preview).Produces<EditorPublishedView>()
            .WithDescription("lp-editor v2 returns siteStyle and native blocks. Legacy schema v1 returns theme and blocks with props.")
            .ProducesValidationProblem().Produces(401).Produces(403).Produces(404);
        editor.MapPost("/{id:guid}/blocks/{blockId}/calculate", CalculateDraft)
            .AddOpenApiOperationTransformer(async (operation, context, ct) =>
            {
                operation.RequestBody!.Content!["application/json"].Schema =
                    await context.GetOrCreateSchemaAsync(typeof(CalculateRequest), null, ct);
            })
            .Produces<PriceQuote>().ProducesValidationProblem().Produces(401).Produces(404)
            .WithDescription("Body: { \"quantity\": 16 }. Calculates the price from the saved draft, so the editor sees it before publication. " +
                "Query parameter segment (guest by default, or member) works as in preview; any other value is 400. " +
                "404: another partner's or missing page, or the block is missing, hidden, not available to the segment, or not a calculator. " +
                "400: invalid quantity or step, reported for the field quantity. Nothing is saved and no revision changes.");
        editor.MapPut("/{id:guid}", Save).Produces<DraftView>();
        editor.MapPost("/{id:guid}/publish", Publish);
        editor.MapPost("/{id:guid}/duplicate", Duplicate).Produces<DraftView>(201)
            .WithDescription("Copy the current draft. Optional query parameter slug sets the new address.")
            .ProducesValidationProblem().Produces(404).Produces(409);
        editor.MapPost("/{id:guid}/unpublish", Unpublish).Produces<DraftView>()
            .WithDescription("Deactivate the public snapshot and keep the draft and publication history.")
            .Produces(404).Produces(409);
        editor.MapDelete("/{id:guid}", Delete).Produces(204)
            .WithDescription("Permanently delete an unpublished page and all snapshots. Requires the current draft revision.")
            .ProducesValidationProblem().Produces(404).Produces(409);
        app.MapGet("/api/public/landings/{slug}", ReadPublished).WithTags("Site").Produces<EditorPublishedView>()
            .WithDescription("lp-editor v2 returns siteStyle and native blocks. Legacy schema v1 returns theme and blocks with props.");
        app.MapPost("/api/public/landings/{slug}/blocks/{blockId}/calculate", Calculate).WithTags("Site")
            .AddOpenApiOperationTransformer(async (operation, context, ct) =>
            {
                operation.RequestBody!.Content!["application/json"].Schema =
                    await context.GetOrCreateSchemaAsync(typeof(CalculateRequest), null, ct);
            })
            .Produces<PriceQuote>().ProducesValidationProblem().Produces(404)
            .WithDescription("Body: { \"quantity\": 16 }. Price and discounts come from the active publication and cannot be sent in the request. " +
                "The visitor segment comes from authorization. 404: no publication, or the block is missing, hidden, " +
                "not available to the segment, or not a calculator. 400: invalid quantity or step, reported for the field quantity.");
    }

    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 100;

    // offset and limit arrive as text: a typed int parameter would turn "abc" or an overflowing
    // number into a binding exception, which the exception handler reports as 500 instead of 400.
    private static async Task<IResult> List(ClaimsPrincipal user, LandingDb db, CancellationToken ct,
        string? offset = null, string? limit = null, string? q = null, string? status = null,
        [FromQuery(Name = "type")] string? kind = null, string? sort = null)
    {
        var errors = new Dictionary<string, string[]>();
        var skip = ParseQueryInt(offset, "offset", 0, 0, int.MaxValue, "an integer, 0 or greater", errors);
        var take = ParseQueryInt(limit, "limit", DefaultPageSize, 1, MaxPageSize, $"an integer from 1 to {MaxPageSize}", errors);
        var filters = LandingListFilters.Parse(status, kind, sort, errors);
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var owner = PartnerId(user);
        var mine = Matching(db, LandingSearch.Pattern(q), filters.Type).AsNoTracking().Where(p => p.PartnerId == owner);
        if (filters.Status is not null) mine = mine.Where(LandingListFilters.StatusPredicate(filters.Status));
        var total = await mine.CountAsync(ct);
        var rows = await LandingListFilters.Order(mine, filters.Sort).Skip(skip).Take(take)
            .Select(p => new { p.Id, p.Slug, p.Draft, p.Revision, p.PublishedRevision, p.UpdatedAt })
            .ToListAsync(ct);

        var items = rows.Select(r =>
        {
            var (name, type, blockCount) = Summary(r.Draft);
            return new LandingCard(r.Id, r.Slug, name, type, r.Revision, r.PublishedRevision, blockCount, r.UpdatedAt);
        }).ToArray();
        return Results.Ok(new LandingList(items, total));
    }

    // The draft name and type live inside the jsonb draft, so the search and the type filter are written in SQL. Both values
    // are parameters, never part of the SQL text. ->> reads a field as text; a draft without it simply does not match.
    private static IQueryable<LandingPage> Matching(LandingDb db, string? pattern, string? type) => (pattern, type) switch
    {
        (not null, not null) => db.Landings.FromSqlInterpolated(
            $@"SELECT * FROM landings WHERE (""Slug"" ILIKE {pattern} ESCAPE '\' OR ""Draft"" ->> 'name' ILIKE {pattern} ESCAPE '\') AND ""Draft"" ->> 'type' = {type}"),
        (not null, null) => db.Landings.FromSqlInterpolated(
            $@"SELECT * FROM landings WHERE ""Slug"" ILIKE {pattern} ESCAPE '\' OR ""Draft"" ->> 'name' ILIKE {pattern} ESCAPE '\'"),
        (null, not null) => db.Landings.FromSqlInterpolated(
            $@"SELECT * FROM landings WHERE ""Draft"" ->> 'type' = {type}"),
        _ => db.Landings
    };

    private static async Task<IResult> Create(CreateLanding input, ClaimsPrincipal user, LandingDb db, CancellationToken ct)
    {
        if (!DocumentRules.ValidSlug(input.Slug)) return Invalid("slug", "Use lowercase Latin letters, digits and separating hyphens.");
        if (DocumentRules.Validate(input.Content) is { } error) return Invalid(error.Path, error.Message);

        var page = new LandingPage
        {
            Id = Guid.NewGuid(), PartnerId = PartnerId(user), Slug = input.Slug,
            Draft = input.Content.GetRawText(),
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.Add(page);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException e) when (e.InnerException is PostgresException
               { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "ux_landings_slug" })
        {
            return Results.Problem(statusCode: 409, detail: "Slug is already in use.");
        }
        return Results.Created($"/api/landings/{page.Id}", View(page));
    }

    private static async Task<IResult> Duplicate(Guid id, ClaimsPrincipal user, LandingDb db, CancellationToken ct,
        string? slug = null)
    {
        var source = await Owned(id, user, db, ct);
        if (source is null) return Results.NotFound();

        // Copy only the editor document. Identity, timestamps and publication state belong to the new page.
        var input = new CreateLanding(slug ?? $"copy-{Guid.NewGuid():N}", Read(source.Draft));
        return await Create(input, user, db, ct);
    }

    private static async Task<IResult> Unpublish(Guid id, PublishDraft input, ClaimsPrincipal user, LandingDb db,
        CancellationToken ct)
    {
        var page = await Owned(id, user, db, ct);
        if (page is null) return Results.NotFound();
        if (input.Revision != page.Revision) return Conflict();

        page.PublishedRevision = null;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(); }
        return Results.Ok(View(page));
    }

    private static async Task<IResult> Delete(Guid id, int revision, ClaimsPrincipal user, LandingDb db, CancellationToken ct)
    {
        var page = await Owned(id, user, db, ct);
        if (page is null) return Results.NotFound();
        if (revision != page.Revision) return Conflict();
        if (page.PublishedRevision is not null)
            return Results.Problem(statusCode: 409, detail: "Unpublish the landing before deleting it.");

        // The foreign key cascades deletion to this page's snapshots only.
        db.Landings.Remove(page);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(); }
        return Results.NoContent();
    }

    private static async Task<IResult> GetDraft(Guid id, ClaimsPrincipal user, LandingDb db, CancellationToken ct)
    {
        var page = await Owned(id, user, db, ct);
        return page is null ? Results.NotFound() : Results.Ok(View(page));
    }

    private static async Task<IResult> Preview(Guid id, HttpContext context, LandingDb db, CancellationToken ct,
        string segment = "guest")
    {
        context.Response.Headers.CacheControl = "private, no-store";
        var page = await Owned(id, context.User, db, ct);
        if (page is null) return Results.NotFound();
        if (segment is not ("guest" or "member")) return Invalid("segment", "Use guest or member.");

        var draft = Read(page.Draft);
        if (DocumentRules.Validate(draft) is { } error) return Invalid(error.Path, error.Message);
        return Results.Ok(ViewForAudience(page.Slug, page.Revision, draft, segment));
    }

    private static async Task<IResult> Save(Guid id, SaveDraft input, ClaimsPrincipal user, LandingDb db, CancellationToken ct)
    {
        var page = await Owned(id, user, db, ct);
        if (page is null) return Results.NotFound();
        if (input.Revision != page.Revision) return Conflict();
        if (DocumentRules.Validate(input.Content) is { } error) return Invalid(error.Path, error.Message);

        page.Draft = input.Content.GetRawText();
        page.Revision++;
        page.UpdatedAt = DateTimeOffset.UtcNow;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(); }
        return Results.Ok(View(page));
    }

    private static async Task<IResult> Publish(Guid id, PublishDraft input, ClaimsPrincipal user, LandingDb db, CancellationToken ct)
    {
        var page = await Owned(id, user, db, ct);
        if (page is null) return Results.NotFound();
        if (input.Revision != page.Revision) return Conflict();

        var draft = Read(page.Draft);
        if (DocumentRules.Validate(draft) is { } error) return Invalid(error.Path, error.Message);
        if (page.PublishedRevision != page.Revision)
        {
            if (draft.GetProperty("blocks").EnumerateArray().All(DocumentRules.Hidden))
                return Invalid("content.blocks", "Add at least one visible block before publishing.");

            // Republishing an unchanged draft reactivates its existing immutable snapshot.
            if (!await db.Publications.AnyAsync(p => p.LandingId == id && p.Revision == page.Revision, ct))
            {
                db.Publications.Add(new Publication
                {
                    LandingId = id, Revision = page.Revision, Content = page.Draft, PublishedAt = DateTimeOffset.UtcNow
                });
            }
            page.PublishedRevision = page.Revision;
            // EF saves the immutable snapshot and its active revision in one transaction.
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return Conflict(); }
            catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return Conflict();
            }
        }
        return Results.Ok(new { page.Slug, page.PublishedRevision, apiPath = $"/api/public/landings/{page.Slug}" });
    }

    private static async Task<IResult> ReadPublished(string slug, HttpContext context, LandingDb db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "private, no-store";
        var snapshot = await FindActiveSnapshot(slug, db, ct);
        if (snapshot is null) return Results.NotFound();
        // Snapshots may predate the current validation rules.
        var content = Read(snapshot.Content);
        if (DocumentRules.Validate(content) is not null) return Results.NotFound();
        return Results.Ok(ViewForAudience(slug, snapshot.Revision, content, Segment(context)));
    }

    private static string CalculatorBlockId(HttpContext context, string blockId)
    {
        // Kestrel preserves %2F in route values. Decode the original segment once
        // so IDs containing a literal "%2F" remain distinct from IDs containing "/".
        if (!blockId.Contains("%2F", StringComparison.OrdinalIgnoreCase))
            return blockId;

        var target = context.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if (string.IsNullOrEmpty(target))
            return blockId;

        var segments = target.Split('?', 2)[0].TrimEnd('/').Split('/');
        return segments.Length >= 2 ? Uri.UnescapeDataString(segments[^2]) : blockId;
    }

    private static async Task<IResult> Calculate(string slug, string blockId, [FromBody] JsonElement body,
        HttpContext context, LandingDb db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "private, no-store";
        var snapshot = await FindActiveSnapshot(slug, db, ct);
        if (snapshot is null) return Results.NotFound();

        var content = Read(snapshot.Content);
        if (DocumentRules.Validate(content) is not null) return Results.NotFound();
        return Answer(PublicCalculation.Run(content, CalculatorBlockId(context, blockId), Segment(context), body));
    }

    // The same calculation for the owner, on the saved draft instead of the active publication. Nothing is written.
    private static async Task<IResult> CalculateDraft(Guid id, string blockId, [FromBody] JsonElement body,
        HttpContext context, LandingDb db, CancellationToken ct, string segment = "guest")
    {
        context.Response.Headers.CacheControl = "private, no-store";
        var page = await Owned(id, context.User, db, ct);
        if (page is null) return Results.NotFound();
        if (segment is not ("guest" or "member")) return Invalid("segment", "Use guest or member.");

        var draft = Read(page.Draft);
        if (DocumentRules.Validate(draft) is { } error) return Invalid(error.Path, error.Message);
        return Answer(PublicCalculation.Run(draft, CalculatorBlockId(context, blockId), segment, body));
    }

    private static IResult Answer(CalculationResult result) => result.Status switch
    {
        CalculationStatus.Ok => Results.Ok(result.Quote),
        CalculationStatus.Invalid => Invalid(result.Error!.Path, result.Error.Message),
        _ => Results.NotFound()
    };

    private sealed record ActiveSnapshot(string Content, int Revision);

    // The publication that visitors see: the snapshot of the revision the page currently points to.
    private static Task<ActiveSnapshot?> FindActiveSnapshot(string slug, LandingDb db, CancellationToken ct) =>
        (from page in db.Landings
         join published in db.Publications on page.Id equals published.LandingId
         where page.Slug == slug && published.Revision == page.PublishedRevision
         select new ActiveSnapshot(published.Content, published.Revision)).SingleOrDefaultAsync(ct);

    private static string Segment(HttpContext context) => context.User.HasClaim("segment", "member") ? "member" : "guest";

    private static object ViewForAudience(string slug, int revision, JsonElement doc, string segment)
    {
        var name = doc.GetProperty("name").GetString()!;
        var type = doc.GetProperty("type").GetString()!;
        var visible = doc.GetProperty("blocks").EnumerateArray().Where(b => DocumentRules.Visible(b, segment));
        if (DocumentRules.IsEditor(doc))
        {
            var blocks = visible.Select(b => b.EnumerateObject()
                .Where(p => p.Name is not ("hidden" or "segments"))
                .ToDictionary(p => p.Name, p => p.Value)).ToArray();
            return new EditorPublishedView(slug, revision, doc.GetProperty("app").GetString()!,
                doc.GetProperty("version").GetInt32(), name, type, doc.GetProperty("siteStyle"), blocks);
        }

        // Existing schema v1 snapshots keep their original public contract.
        var legacy = visible.Select(b => new PublicBlock(b.GetProperty("id").GetString()!,
            b.GetProperty("type").GetString()!, b.GetProperty("props"))).ToArray();
        return new PublishedView(slug, revision, name, type, doc.GetProperty("theme"), legacy, 1);
    }

    private static string PartnerId(ClaimsPrincipal user) => user.FindFirst("partner_id")!.Value;
    private static Task<LandingPage?> Owned(Guid id, ClaimsPrincipal user, LandingDb db, CancellationToken ct)
    {
        var owner = PartnerId(user);
        return db.Landings.SingleOrDefaultAsync(p => p.Id == id && p.PartnerId == owner, ct);
    }

    private static int ParseQueryInt(string? raw, string name, int fallback, int min, int max, string expected,
        Dictionary<string, string[]> errors)
    {
        if (raw is null) return fallback;
        if (!int.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
            || value < min || value > max)
        {
            errors[name] = [$"{name} must be {expected}."];
            return fallback;
        }
        return value;
    }

    private static (string Name, string Type, int BlockCount) Summary(string draft)
    {
        using var doc = JsonDocument.Parse(draft);
        var root = doc.RootElement;
        return (root.GetProperty("name").GetString() ?? "", root.GetProperty("type").GetString() ?? "",
            root.GetProperty("blocks").GetArrayLength());
    }

    private static JsonElement Read(string json) => JsonElement.Parse(json);
    private static DraftView View(LandingPage p) => new(p.Id, p.Slug, p.Revision, p.PublishedRevision, Read(p.Draft));
    private static IResult Invalid(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });
    private static IResult Conflict() => Results.Problem(statusCode: 409, detail: "Reload the current revision before retrying.");
}
