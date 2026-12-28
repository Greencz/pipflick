using Jellyfin.Database.Implementations.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Jellyfin.Database.Implementations.ModelConfiguration;

/// <summary>
/// FluentAPI configuration for the PushDevice entity.
/// </summary>
public class PushDeviceConfiguration : IEntityTypeConfiguration<PushDevice>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<PushDevice> builder)
    {
        builder.Property(e => e.Endpoint).HasMaxLength(PushDevice.MaxEndpointLength);
        builder.HasIndex(e => e.Endpoint).IsUnique();
        builder.HasIndex(e => new { e.UserId, e.DeviceId });
        builder.HasOne<User>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
