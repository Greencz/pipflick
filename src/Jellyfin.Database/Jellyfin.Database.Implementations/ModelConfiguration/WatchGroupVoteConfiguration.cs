using Jellyfin.Database.Implementations.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jellyfin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the WatchGroupVote entity.
/// </summary>
public class WatchGroupVoteConfiguration : IEntityTypeConfiguration<WatchGroupVote>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WatchGroupVote> builder)
    {
        builder.HasKey(e => new { e.SuggestionId, e.UserId });
        builder.HasOne(e => e.Suggestion).WithMany(e => e.Votes).HasForeignKey(e => e.SuggestionId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(e => e.User).WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
