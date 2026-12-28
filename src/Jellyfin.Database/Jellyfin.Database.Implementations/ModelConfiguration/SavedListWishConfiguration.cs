using Jellyfin.Database.Implementations.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jellyfin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the SavedListWish entity.
/// </summary>
public class SavedListWishConfiguration : IEntityTypeConfiguration<SavedListWish>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<SavedListWish> builder)
    {
        builder.HasKey(e => new { e.ListId, e.Kind, e.ExternalId });
    }
}
