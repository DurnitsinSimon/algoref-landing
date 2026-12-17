using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Landing.Api.Media;

internal sealed class MediaFile
{
    private MediaFile() { }

    public Guid Id { get; private set; }
    public string PartnerId { get; private set; } = null!;
    public string ObjectKey { get; private set; } = null!;
    public string OriginalName { get; private set; } = null!;
    public string ContentType { get; private set; } = null!;
    public long SizeBytes { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static MediaFile Create(string partnerId, string originalName, string contentType, long sizeBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(partnerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(originalName);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sizeBytes);
        var name = Path.GetFileName(originalName.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.Length > 255 || name.Any(char.IsControl))
            throw new ArgumentException("Invalid file name.", nameof(originalName));
        if (contentType.Length > 127 || contentType.Any(char.IsControl))
            throw new ArgumentException("Invalid content type.", nameof(contentType));

        var id = Guid.NewGuid();
        return new MediaFile
        {
            Id = id, PartnerId = partnerId, OriginalName = name,
            ObjectKey = $"images/{id:N}", ContentType = contentType,
            SizeBytes = sizeBytes, CreatedAt = DateTimeOffset.UtcNow
        };
    }
}

internal sealed class MediaFileConfiguration : IEntityTypeConfiguration<MediaFile>
{
    public void Configure(EntityTypeBuilder<MediaFile> file)
    {
        file.ToTable("media_files", table =>
            table.HasCheckConstraint("ck_media_files_size", "\"SizeBytes\" > 0"));
        file.HasKey(f => f.Id);
        file.Property(f => f.Id).ValueGeneratedNever();
        file.Property(f => f.OriginalName).HasMaxLength(255);
        file.Property(f => f.ContentType).HasMaxLength(127);
        file.Property(f => f.ObjectKey).HasMaxLength(255);
        file.HasIndex(f => f.ObjectKey).IsUnique();
        file.HasIndex(f => new { f.PartnerId, f.CreatedAt, f.Id });
    }
}
