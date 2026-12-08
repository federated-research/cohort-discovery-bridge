using CofindBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace CofindBridge.Repositories.DbContexts;

public class ApplicationDbContext : DbContext
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options)
    {
    }

    public DbSet<JobSubmission> JobSubmissions { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<JobSubmission>().HasIndex(j => j.JobUuid).IsUnique();
    }
}
