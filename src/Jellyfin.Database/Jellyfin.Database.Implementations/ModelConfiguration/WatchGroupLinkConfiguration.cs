using Jellyfin.Database.Implementations.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jellyfin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the WatchGroupLink entity.
/// </summary>
public class WatchGroupLinkConfiguration : IEntityTypeConfiguration<WatchGroupLink>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WatchGroupLink> builder)
    {
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Url).HasMaxLength(WatchGroupLink.MaxUrlLength);
        builder.Property(e => e.Title).HasMaxLength(WatchGroupLink.MaxTitleLength);
        builder.HasOne(e => e.Group).WithMany(e => e.Links).HasForeignKey(e => e.GroupId).OnDelete(DeleteBehavior.Cascade);
    }
}
