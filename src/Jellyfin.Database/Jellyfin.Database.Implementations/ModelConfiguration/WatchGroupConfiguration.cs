using Jellyfin.Database.Implementations.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jellyfin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the WatchGroup entity.
/// </summary>
public class WatchGroupConfiguration : IEntityTypeConfiguration<WatchGroup>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WatchGroup> builder)
    {
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.HasMany(e => e.Members).WithOne(e => e.Group).HasForeignKey(e => e.GroupId).OnDelete(DeleteBehavior.Cascade);
    }
}
