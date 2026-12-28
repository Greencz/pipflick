using Jellyfin.Database.Implementations.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jellyfin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the SubtitleFitEntry entity.
/// </summary>
public class SubtitleFitEntryConfiguration : IEntityTypeConfiguration<SubtitleFitEntry>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<SubtitleFitEntry> builder)
    {
        builder.HasKey(e => new { e.ItemId, e.Track });
        builder.HasOne<BaseItemEntity>().WithMany().HasForeignKey(e => e.ItemId).OnDelete(DeleteBehavior.Cascade);
    }
}
