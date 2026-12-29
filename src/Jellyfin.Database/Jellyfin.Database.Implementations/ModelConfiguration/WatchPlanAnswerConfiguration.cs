using Jellyfin.Database.Implementations.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jellyfin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the WatchPlanAnswer entity.
/// </summary>
public class WatchPlanAnswerConfiguration : IEntityTypeConfiguration<WatchPlanAnswer>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WatchPlanAnswer> builder)
    {
        builder.HasKey(e => new { e.PlanId, e.UserId });
        builder.HasOne(e => e.Plan).WithMany(e => e.Answers).HasForeignKey(e => e.PlanId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(e => e.User).WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
