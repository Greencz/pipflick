using Jellyfin.Database.Implementations.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jellyfin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the WatchGroupInvitation entity.
/// </summary>
public class WatchGroupInvitationConfiguration : IEntityTypeConfiguration<WatchGroupInvitation>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WatchGroupInvitation> builder)
    {
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.HasIndex(e => e.CodeHash).IsUnique();
        builder.HasOne(e => e.Group).WithMany(e => e.Invitations).HasForeignKey(e => e.GroupId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(e => e.Creator).WithMany().HasForeignKey(e => e.CreatedBy).OnDelete(DeleteBehavior.Cascade);
    }
}
