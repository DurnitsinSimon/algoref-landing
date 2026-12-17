using Landing.Api.Landings;
using Microsoft.EntityFrameworkCore;

namespace Landing.Api.Media;

// A development-only round trip through the real SDK and PostgreSQL.
internal static class MediaCheck
{
    public static async Task RunAsync(LandingDb db, IMediaStorage storage, CancellationToken ct)
    {
        var png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
        var file = MediaFile.Create("storage-check", "check.png", "image/png", png.Length);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.MediaFiles.Add(file);
        await db.SaveChangesAsync(ct);
        var saved = await db.MediaFiles.AsNoTracking()
            .SingleAsync(f => f.Id == file.Id && f.PartnerId == file.PartnerId, ct);
        using var input = new MemoryStream(png);
        await storage.UploadAsync(saved, input, ct);
        try
        {
            using var output = new MemoryStream();
            await storage.CopyToAsync(saved, output, ct);
            if (saved.SizeBytes != output.Length || !png.SequenceEqual(output.ToArray()))
                throw new InvalidDataException("Media check failed: downloaded bytes differ.");
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await storage.DeleteAsync(saved, cleanup.Token);
        }
        await tx.RollbackAsync(ct);
        Console.WriteLine("PASS: media metadata round trip, S3 upload, download and cleanup.");
    }
}
