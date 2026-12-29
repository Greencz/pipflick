using Jellyfin.Database.Implementations.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jellyfin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the WatchPlan entity.
/// </summary>
public class WatchPlanConfiguration : IEntityTypeConfiguration<WatchPlan>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WatchPlan> builder)
    {
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Url).HasMaxLength(WatchGroupLink.MaxUrlLength);
        builder.Property(e => e.LinkTitle).HasMaxLength(WatchGroupLink.MaxTitleLength);
        builder.HasOne(e => e.Group).WithOne(e => e.Plan).HasForeignKey<WatchPlan>(e => e.GroupId).OnDelete(DeleteBehavior.Cascade);
    }
}
