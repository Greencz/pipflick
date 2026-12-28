using Jellyfin.Database.Implementations.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jellyfin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the Friendship entity.
/// </summary>
public class FriendshipConfiguration : IEntityTypeConfiguration<Friendship>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Friendship> builder)
    {
        builder.HasKey(e => new { e.UserId, e.FriendId });
        builder.HasIndex(e => e.FriendId);
        builder.HasOne<User>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<User>().WithMany().HasForeignKey(e => e.FriendId).OnDelete(DeleteBehavior.Cascade);
    }
}
