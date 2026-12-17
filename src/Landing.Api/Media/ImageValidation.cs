using SkiaSharp;

namespace Landing.Api.Media;

internal static class ImageValidation
{
    internal const int MaxBytes = 5 * 1024 * 1024;
    private const int MaxSide = 8192;
    private const long MaxPixels = 16_000_000;
    // Bound the number of decoded RGBA buffers held concurrently.
    private static readonly SemaphoreSlim DecodeSlots = new(2);

    internal static async Task<string?> ValidateAsync(IFormFile file, CancellationToken ct)
    {
        if (file.Length == 0) return "The image is empty.";
        if (file.Length > MaxBytes) return "The image exceeds 5 MiB.";
        var mime = Path.GetExtension(file.FileName).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            _ => null
        };
        if (mime is null) return "Choose a PNG, JPEG or WebP file.";
        if (!string.Equals(file.ContentType, mime, StringComparison.OrdinalIgnoreCase))
            return "The declared content type does not match the file extension.";

        await DecodeSlots.WaitAsync(ct);
        try
        {
            using var buffer = new MemoryStream((int)file.Length);
            await file.CopyToAsync(buffer, ct);
            using var data = SKData.CreateCopy(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
            using var codec = SKCodec.Create(data);
            if (codec is null) return "Cannot read the image.";
            var actual = codec.EncodedFormat switch
            {
                SKEncodedImageFormat.Jpeg => "image/jpeg",
                SKEncodedImageFormat.Png => "image/png",
                SKEncodedImageFormat.Webp => "image/webp",
                _ => null
            };
            if (actual != mime) return "Image bytes do not match the declared format.";

            var (width, height) = (codec.Info.Width, codec.Info.Height);
            if (width is <= 0 or > MaxSide || height is <= 0 or > MaxSide || (long)width * height > MaxPixels)
                return "Maximum dimensions are 8192 per side and 16 megapixels.";
            if (codec.FrameCount > 1) return "Animated images are not supported.";

            ct.ThrowIfCancellationRequested();
            using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
            return codec.GetPixels(bitmap.Info, bitmap.GetPixels()) == SKCodecResult.Success
                ? null : "The image data is incomplete or invalid.";
        }
        finally
        {
            DecodeSlots.Release();
        }
    }
}
