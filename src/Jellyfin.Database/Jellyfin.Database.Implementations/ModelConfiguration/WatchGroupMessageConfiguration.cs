using Jellyfin.Database.Implementations.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jellyfin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the WatchGroupMessage entity.
/// </summary>
public class WatchGroupMessageConfiguration : IEntityTypeConfiguration<WatchGroupMessage>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WatchGroupMessage> builder)
    {
        builder.Property(e => e.Text).HasMaxLength(WatchGroupMessage.MaxLength);
        builder.HasIndex(e => new { e.GroupId, e.Id });
        builder.HasOne(e => e.Group).WithMany().HasForeignKey(e => e.GroupId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(e => e.User).WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
