using Jellyfin.Database.Implementations.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jellyfin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the WatchGroupMember entity.
/// </summary>
public class WatchGroupMemberConfiguration : IEntityTypeConfiguration<WatchGroupMember>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WatchGroupMember> builder)
    {
        builder.HasKey(e => new { e.GroupId, e.UserId });
        builder.HasOne(e => e.User).WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
