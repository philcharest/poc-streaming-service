using Microsoft.EntityFrameworkCore;

namespace Backend.Data;

public sealed class ProgressDb(DbContextOptions<ProgressDb> options) : DbContext(options)
{
    public DbSet<PlaybackProgress> Progress => Set<PlaybackProgress>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // A user has one durable progress row per video; later heartbeat events update this row.
        modelBuilder.Entity<PlaybackProgress>()
            .HasKey(progress => new { progress.UserId, progress.VideoId });
    }
}
