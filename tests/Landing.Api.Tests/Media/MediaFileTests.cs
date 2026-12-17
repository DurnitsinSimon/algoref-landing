using Landing.Api.Media;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Landing.Api.Tests.Media;

public class MediaFileTests
{
    [Theory]
    [InlineData(@"C:\fakepath\cover.png")]
    [InlineData("../../cover.png")]
    [InlineData("cover.png")]
    public void KeyDoesNotContainUserInput(string name)
    {
        var file = MediaFile.Create("partner-a", name, "image/png", 68);
        Assert.Equal("cover.png", file.OriginalName);
        Assert.Equal($"images/{file.Id:N}", file.ObjectKey);
        Assert.NotEqual(file.ObjectKey, MediaFile.Create("partner-a", name, "image/png", 68).ObjectKey);
        Assert.Equal("partner-a", file.PartnerId);
        Assert.Equal(TimeSpan.Zero, file.CreatedAt.Offset);
    }

    [Theory]
    [InlineData("", "a.png", "image/png", 1)]
    [InlineData("a", "folder/", "image/png", 1)]
    [InlineData("a", "a\nb.png", "image/png", 1)]
    [InlineData("a", "a.png", "image/png\r\n", 1)]
    [InlineData("a", "a.png", "image/png", 0)]
    [InlineData("a", "a.png", "image/png", -1)]
    public void RejectsInvalidMetadata(string partner, string name, string contentType, long size) =>
        Assert.ThrowsAny<ArgumentException>(() => MediaFile.Create(partner, name, contentType, size));

    [Fact]
    public void MissingCredentialsFailBeforeContactingStorage()
    {
        var services = new ServiceCollection();
        services.AddMedia(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();
        Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IMediaStorage>());
    }
}
