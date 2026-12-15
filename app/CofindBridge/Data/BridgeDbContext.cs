using Microsoft.EntityFrameworkCore;
using System.Reflection.Emit;

namespace CofindBridge.Data;

public class BridgeDbContext : DbContext
{
    public BridgeDbContext(DbContextOptions<BridgeDbContext> options) : base(options)
    {
    }

    public DbSet<Collection> Collections => Set<Collection>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Collection>(entity =>
        {
            entity.HasKey(c => c.CollectionId);
            entity.Property(c => c.TreName).IsRequired();
            entity.HasIndex(c => c.ConsortiumId);
        });
    }
}
