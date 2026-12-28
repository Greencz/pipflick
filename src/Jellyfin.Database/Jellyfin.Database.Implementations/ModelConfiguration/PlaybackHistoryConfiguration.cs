using Jellyfin.Database.Implementations.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jellyfin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the PlaybackHistory entity.
/// </summary>
public class PlaybackHistoryConfiguration : IEntityTypeConfiguration<PlaybackHistory>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<PlaybackHistory> builder)
    {
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.HasIndex(e => new { e.UserId, e.DateStarted });
        builder.HasOne<User>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
