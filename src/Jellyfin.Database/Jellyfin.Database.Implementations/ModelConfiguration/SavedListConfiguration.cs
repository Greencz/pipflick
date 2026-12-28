using Jellyfin.Database.Implementations.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jellyfin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the SavedList entity.
/// </summary>
public class SavedListConfiguration : IEntityTypeConfiguration<SavedList>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<SavedList> builder)
    {
        builder.HasKey(e => e.Id);
        builder.HasMany(e => e.Members).WithOne().HasForeignKey(e => e.ListId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(e => e.Items).WithOne().HasForeignKey(e => e.ListId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(e => e.Wishes).WithOne().HasForeignKey(e => e.ListId).OnDelete(DeleteBehavior.Cascade);
    }
}
