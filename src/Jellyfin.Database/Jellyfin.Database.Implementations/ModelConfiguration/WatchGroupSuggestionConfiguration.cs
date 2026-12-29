using Jellyfin.Database.Implementations.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jellyfin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the WatchGroupSuggestion entity.
/// </summary>
public class WatchGroupSuggestionConfiguration : IEntityTypeConfiguration<WatchGroupSuggestion>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<WatchGroupSuggestion> builder)
    {
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Url).HasMaxLength(WatchGroupLink.MaxUrlLength);
        builder.Property(e => e.LinkTitle).HasMaxLength(WatchGroupLink.MaxTitleLength);
        builder.HasOne(e => e.Group).WithMany(e => e.Suggestions).HasForeignKey(e => e.GroupId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(e => e.Suggester).WithMany().HasForeignKey(e => e.SuggestedBy).OnDelete(DeleteBehavior.Cascade);
    }
}
