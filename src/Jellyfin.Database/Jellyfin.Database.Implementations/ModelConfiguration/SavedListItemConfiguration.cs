using Jellyfin.Database.Implementations.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jellyfin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the SavedListItem entity.
/// </summary>
public class SavedListItemConfiguration : IEntityTypeConfiguration<SavedListItem>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<SavedListItem> builder)
    {
        builder.HasKey(e => new { e.ListId, e.ItemId });
    }
}
