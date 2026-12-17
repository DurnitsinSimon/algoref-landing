using System.Security.Claims;
using Amazon.Runtime;
using Landing.Api.Landings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Landing.Api.Media;

internal sealed record UploadedImage(Guid Id, string OriginalName, string ContentType, long SizeBytes,
    DateTimeOffset CreatedAt);

internal static class MediaRoutes
{
    internal static void MapMediaRoutes(this WebApplication app)
    {
        app.MapPost("/api/media/images", Upload)
            .WithTags("Media").RequireAuthorization("partner")
            // LocalPartner authenticates only via the Authorization header, never cookies.
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(ImageValidation.MaxBytes + 64 * 1024))
            .WithDescription("Send one PNG, JPEG or WebP as multipart field file. Maximum 5 MiB and 16 megapixels.")
            .Produces<UploadedImage>(201).ProducesValidationProblem()
            .Produces(401).Produces(403).Produces(413).Produces(415).ProducesProblem(503);
    }

    private static async Task<IResult> Upload(IFormFile? file, HttpRequest request, ClaimsPrincipal user,
        LandingDb db, IMediaStorage storage, ILogger<UploadedImage> logger, CancellationToken ct)
    {
        if (file is null || request.Form.Files.Count != 1)
            return Invalid("Select exactly one image in the file field.");
        if (file.Length > ImageValidation.MaxBytes)
            return Results.Problem(statusCode: 413, detail: "The image exceeds 5 MiB.");
        if (await ImageValidation.ValidateAsync(file, ct) is { } error) return Invalid(error);

        MediaFile media;
        try
        {
            media = MediaFile.Create(user.FindFirstValue("partner_id")!, file.FileName,
                file.ContentType.ToLowerInvariant(), file.Length);
        }
        catch (ArgumentException)
        {
            return Invalid("Invalid image name.");
        }

        try
        {
            await using var source = file.OpenReadStream();
            await storage.UploadAsync(media, source, ct);
        }
        catch (Exception ex) when (ex is AmazonClientException or AmazonServiceException or IOException
            or HttpRequestException || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Image storage failed for {MediaId}", media.Id);
            return Results.Problem(statusCode: 503, detail: "Image storage is unavailable.");
        }

        try
        {
            db.MediaFiles.Add(media);
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            // A disconnected client must not cancel compensation for a failed metadata insert.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try { await storage.DeleteAsync(media, timeout.Token); }
            catch (Exception cleanup)
            {
                logger.LogError(cleanup, "Failed to clean up orphan object {ObjectKey}", media.ObjectKey);
            }
            if (ex is not DbUpdateException) throw;
            logger.LogError(ex, "Metadata insert failed for {MediaId}", media.Id);
            return Results.Problem(statusCode: 503, detail: "Could not save image metadata.");
        }

        return Results.Json(new UploadedImage(media.Id, media.OriginalName, media.ContentType,
            media.SizeBytes, media.CreatedAt), statusCode: 201);
    }

    private static IResult Invalid(string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { ["file"] = [message] });
}
