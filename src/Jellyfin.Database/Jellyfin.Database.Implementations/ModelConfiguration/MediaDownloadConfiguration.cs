using Jellyfin.Database.Implementations.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jellyfin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the MediaDownload entity.
/// </summary>
public class MediaDownloadConfiguration : IEntityTypeConfiguration<MediaDownload>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<MediaDownload> builder)
    {
        builder.HasKey(e => new { e.Kind, e.ExternalId });
    }
}
