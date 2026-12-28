using Jellyfin.Database.Implementations.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jellyfin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the SubtitleTiming entity.
/// </summary>
public class SubtitleTimingConfiguration : IEntityTypeConfiguration<SubtitleTiming>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<SubtitleTiming> builder)
    {
        builder.HasKey(e => new { e.UserId, e.ItemId, e.Track });
        builder.HasIndex(e => new { e.ItemId, e.Track });
        builder.HasOne<User>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
