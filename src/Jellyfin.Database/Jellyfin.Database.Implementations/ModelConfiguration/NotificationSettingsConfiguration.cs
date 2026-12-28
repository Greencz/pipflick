using Jellyfin.Database.Implementations.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jellyfin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the NotificationSettings entity.
/// </summary>
public class NotificationSettingsConfiguration : IEntityTypeConfiguration<NotificationSettings>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<NotificationSettings> builder)
    {
        builder.HasKey(e => e.UserId);
        builder.HasOne<User>().WithOne().HasForeignKey<NotificationSettings>(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
