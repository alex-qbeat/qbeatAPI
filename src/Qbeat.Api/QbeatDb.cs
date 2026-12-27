using Microsoft.EntityFrameworkCore;

namespace Qbeat.Api;

public enum FavouriteKind { Artist, Album, Track }

public sealed class Favourite
{
    public required string UserId { get; set; }
    public FavouriteKind Kind { get; set; }
    public long ItemId { get; set; } // Deezer ID
    public DateTimeOffset AddedAt { get; set; }
}

// User data in Postgres. Unlike CacheDb it must survive schema changes, so it uses migrations.
public sealed class QbeatDb(DbContextOptions<QbeatDb> options) : DbContext(options)
{
    public DbSet<Favourite> Favourites => Set<Favourite>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var favourite = modelBuilder.Entity<Favourite>();
        favourite.HasKey(f => new { f.UserId, f.Kind, f.ItemId });
        favourite.Property(f => f.UserId).HasMaxLength(100);
        favourite.Property(f => f.Kind).HasConversion<string>().HasMaxLength(10);
    }
}
