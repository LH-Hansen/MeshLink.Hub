using Microsoft.EntityFrameworkCore;
using MeshLink.Hub.Models;

namespace MeshLink.Hub.Data;

public class HubDbContext(
    DbContextOptions<HubDbContext> options) : DbContext(options)
{
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<Capability> Capabilities => Set<Capability>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<Device>()
            .HasIndex(d => d.HardwareId)
            .IsUnique();

        builder.Entity<Capability>()
            .HasIndex(c => new { c.DeviceId, c.Key })
            .IsUnique();
    }
}