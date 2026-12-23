using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Qbeat.Api;

public sealed class CacheEntry
{
    public required string Key { get; set; }
    public required string Kind { get; set; }
    public required string Json { get; set; }
    public long ExpiresAt { get; set; } // unix seconds; SQLite can't compare DateTimeOffset
}

public sealed class CacheDb(DbContextOptions<CacheDb> options) : DbContext(options)
{
    public DbSet<CacheEntry> Entries => Set<CacheEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<CacheEntry>().HasKey(e => e.Key);
}

public sealed record KindCount(string Kind, int Count);
public sealed record CacheStats(int Total, int Expired, List<KindCount> ByKind);

// Upstream sources are rate limited, so every lookup goes through here.
public sealed class Cache(CacheDb db, TimeProvider clock)
{
    public async Task<T> GetOrAddAsync<T>(string kind, string key, TimeSpan ttl, Func<Task<T>> create, CancellationToken ct)
    {
        var id = $"{kind}:{key}";
        var now = Now();
        var entry = await db.Entries.FindAsync([id], ct);
        if (entry is not null && entry.ExpiresAt > now)
        {
            return JsonSerializer.Deserialize<T>(entry.Json)!;
        }

        var value = await create();
        var json = JsonSerializer.Serialize(value);
        var expiresAt = now + (long)ttl.TotalSeconds;
        if (entry is null)
        {
            db.Entries.Add(new CacheEntry { Key = id, Kind = kind, Json = json, ExpiresAt = expiresAt });
        }
        else
        {
            entry.Json = json;
            entry.ExpiresAt = expiresAt;
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear(); // a concurrent request cached the same key first
        }
        return value;
    }

    public async Task<CacheStats> StatsAsync(CancellationToken ct)
    {
        var byKind = await db.Entries
            .GroupBy(e => e.Kind)
            .Select(g => new KindCount(g.Key, g.Count()))
            .ToListAsync(ct);
        var now = Now();
        return new CacheStats(
            byKind.Sum(k => k.Count),
            await db.Entries.CountAsync(e => e.ExpiresAt <= now, ct),
            byKind);
    }

    public Task<int> PurgeExpiredAsync(CancellationToken ct)
    {
        var now = Now();
        return db.Entries.Where(e => e.ExpiresAt <= now).ExecuteDeleteAsync(ct);
    }

    public Task<int> ClearAsync(CancellationToken ct) => db.Entries.ExecuteDeleteAsync(ct);

    private long Now() => clock.GetUtcNow().ToUnixTimeSeconds();
}
