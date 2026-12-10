using IsUsernameTakenBloom.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace IsUsernameTakenBloom.Persistence;

public class AppDbContext(DbContextOptions<AppDbContext> options)
    : DbContext(options)
{
    public DbSet<Username> Usernames => Set<Username>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(
            typeof(AppDbContext).Assembly
        );
    }
}