using Jellyfin.Database.Implementations.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jellyfin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the MediaRequest entity.
/// </summary>
public class MediaRequestConfiguration : IEntityTypeConfiguration<MediaRequest>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<MediaRequest> builder)
    {
        builder.HasKey(e => e.Id);
        builder.HasIndex(e => new { e.UserId, e.Kind, e.ExternalId }).IsUnique();
        builder.HasOne<User>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
