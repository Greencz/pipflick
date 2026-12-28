using Jellyfin.Database.Implementations.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jellyfin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the HiddenTitle entity.
/// </summary>
public class HiddenTitleConfiguration : IEntityTypeConfiguration<HiddenTitle>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<HiddenTitle> builder)
    {
        builder.HasKey(e => new { e.UserId, e.ItemId });
        builder.HasOne<User>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
