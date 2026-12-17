using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;

namespace Landing.Api.Media;

internal sealed class StorageOptions
{
    public string Endpoint { get; set; } = "";
    public string Bucket { get; set; } = "";
    public string AccessKey { get; set; } = "";
    public string SecretKey { get; set; } = "";
    public string Region { get; set; } = "us-east-1";
}

internal static class MediaModule
{
    public static void AddMedia(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<StorageOptions>()
            .Bind(configuration.GetSection("Storage"))
            .Validate(o => Uri.TryCreate(o.Endpoint, UriKind.Absolute, out var uri)
                && uri.Scheme is "http" or "https" && uri.UserInfo.Length == 0,
                "Set Storage:Endpoint to the S3 service URL.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Bucket) && !string.IsNullOrWhiteSpace(o.Region),
                "Set Storage:Bucket and Storage:Region.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.AccessKey) && !string.IsNullOrWhiteSpace(o.SecretKey),
                "Set Storage:AccessKey and Storage:SecretKey.");

        services.AddSingleton<IAmazonS3>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<StorageOptions>>().Value;
            return new AmazonS3Client(new BasicAWSCredentials(options.AccessKey, options.SecretKey),
                new AmazonS3Config
                {
                    ServiceURL = options.Endpoint,
                    ForcePathStyle = true,
                    AuthenticationRegion = options.Region
                });
        });
        services.AddSingleton<IMediaStorage, S3MediaStorage>();
    }
}

internal interface IMediaStorage
{
    Task UploadAsync(MediaFile file, Stream source, CancellationToken ct);
    Task CopyToAsync(MediaFile file, Stream destination, CancellationToken ct);
    Task DeleteAsync(MediaFile file, CancellationToken ct);
}

internal sealed class S3MediaStorage(IAmazonS3 client, IOptions<StorageOptions> options) : IMediaStorage
{
    private readonly string _bucket = options.Value.Bucket;

    public async Task UploadAsync(MediaFile file, Stream source, CancellationToken ct)
    {
        await client.PutObjectAsync(new PutObjectRequest
        {
            BucketName = _bucket, Key = file.ObjectKey,
            InputStream = source, ContentType = file.ContentType,
            AutoCloseStream = false, AutoResetStreamPosition = false,
            IfNoneMatch = "*"
        }, ct);
    }

    public async Task CopyToAsync(MediaFile file, Stream destination, CancellationToken ct)
    {
        using var response = await client.GetObjectAsync(_bucket, file.ObjectKey, ct);
        await response.ResponseStream.CopyToAsync(destination, ct);
    }

    public async Task DeleteAsync(MediaFile file, CancellationToken ct)
    {
        await client.DeleteObjectAsync(_bucket, file.ObjectKey, ct);
    }
}
