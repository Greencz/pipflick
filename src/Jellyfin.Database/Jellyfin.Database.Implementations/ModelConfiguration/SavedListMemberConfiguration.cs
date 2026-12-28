using Jellyfin.Database.Implementations.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jellyfin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the SavedListMember entity.
/// </summary>
public class SavedListMemberConfiguration : IEntityTypeConfiguration<SavedListMember>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<SavedListMember> builder)
    {
        builder.HasKey(e => new { e.ListId, e.UserId });
        builder.HasOne<User>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
