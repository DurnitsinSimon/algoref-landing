using Landing.Api.Media;
using Microsoft.AspNetCore.Http;
using SkiaSharp;

namespace Landing.Api.Tests.Media;

public class ImageValidationTests
{
    private static byte[] Encode(SKEncodedImageFormat format, int width = 32)
    {
        using var bitmap = new SKBitmap(width, 16);
        bitmap.Erase(SKColors.MediumPurple);
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(format, 90);
        return encoded.ToArray();
    }

    private static async Task<string?> Validate(byte[] bytes, string name = "cover.png", string type = "image/png")
    {
        using var input = new MemoryStream(bytes);
        var file = new FormFile(input, 0, bytes.Length, "file", name)
        {
            Headers = new HeaderDictionary(), ContentType = type
        };
        return await ImageValidation.ValidateAsync(file, CancellationToken.None);
    }

    [Theory]
    [InlineData(SKEncodedImageFormat.Png, "обложка.PNG", "image/png")]
    [InlineData(SKEncodedImageFormat.Jpeg, "photo.jpg", "image/jpeg")]
    [InlineData(SKEncodedImageFormat.Jpeg, "photo.jpeg", "image/jpeg")]
    [InlineData(SKEncodedImageFormat.Webp, "photo.webp", "image/webp")]
    public async Task AcceptsSupportedImages(SKEncodedImageFormat format, string name, string mime) =>
        Assert.Null(await Validate(Encode(format), name, mime));

    [Fact]
    public async Task RejectsEmptyOrOversizedFiles()
    {
        Assert.NotNull(await Validate([]));
        Assert.NotNull(await Validate(new byte[ImageValidation.MaxBytes + 1]));
    }

    [Fact]
    public async Task RejectsTruncatedImageAndNonImage()
    {
        var png = Encode(SKEncodedImageFormat.Png);
        Assert.NotNull(await Validate(png[..(png.Length / 2)]));
        Assert.NotNull(await Validate("not a PNG"u8.ToArray()));
    }

    [Fact]
    public async Task ChecksBytesExtensionAndMimeIndependently()
    {
        var png = Encode(SKEncodedImageFormat.Png);
        Assert.NotNull(await Validate(png, "a.jpg", "image/jpeg"));
        Assert.NotNull(await Validate(png, "a.png", "image/jpeg"));
        Assert.NotNull(await Validate(png, "a.svg", "image/svg+xml"));
    }

    [Fact]
    public async Task RejectsExcessiveWidth() =>
        Assert.NotNull(await Validate(Encode(SKEncodedImageFormat.Png, 8193)));
}
