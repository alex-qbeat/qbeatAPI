using Qbeat.Api.Sources;

namespace Qbeat.Api;

public sealed class MusicService(DeezerClient deezer, ITunesClient itunes, WikipediaClient wiki, Cache cache)
{
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);
    private static readonly TimeSpan Week = TimeSpan.FromDays(7);

    public Task<SearchResult> SearchAsync(string q, CancellationToken ct) =>
        cache.GetOrAddAsync("search", Key(q), Day, async () =>
        {
            var artists = deezer.SearchArtistsAsync(q, ct);
            var albums = deezer.SearchAlbumsAsync(q, ct);
            var tracks = deezer.SearchTracksAsync(q, ct);
            return new SearchResult(await artists, await albums, await tracks);
        }, ct);

    // Matches local file tags (artist/album/track) to Deezer IDs.
    public Task<LookupResult> LookupAsync(string artist, string? album, string? track, CancellationToken ct) =>
        cache.GetOrAddAsync("lookup", Key($"{artist}|{album}|{track}"), Week, async () =>
        {
            var artists = await deezer.SearchArtistsAsync(artist, ct);
            var bestArtist = artists.FirstOrDefault(a => a.Name.Equals(artist, StringComparison.OrdinalIgnoreCase))
                ?? artists.FirstOrDefault();
            var albums = album is null
                ? []
                : await deezer.SearchAlbumsAsync($"artist:{Quote(artist)} album:{Quote(album)}", ct);
            var tracks = track is null
                ? []
                : await deezer.SearchTracksAsync($"artist:{Quote(artist)} track:{Quote(track)}", ct);
            return new LookupResult(bestArtist, albums.FirstOrDefault(), tracks.FirstOrDefault());
        }, ct);

    public Task<Artist> GetArtistAsync(long id, CancellationToken ct) =>
        cache.GetOrAddAsync("artist", id.ToString(), Week, async () =>
        {
            var artist = await deezer.GetArtistAsync(id, ct);
            return artist with { Bio = await Optional(() => wiki.BioAsync(artist.Name, ct), ct) };
        }, ct);

    public Task<Album> GetAlbumAsync(long id, CancellationToken ct) =>
        cache.GetOrAddAsync("album", id.ToString(), Week, () => deezer.GetAlbumAsync(id, ct), ct);

    public Task<TrackSummary> GetTrackAsync(long id, CancellationToken ct) =>
        cache.GetOrAddAsync("track", id.ToString(), Week, () => deezer.GetTrackAsync(id, ct), ct);

    // Deezer cover first, iTunes as fallback. Null when neither has one.
    public async Task<AlbumArt?> GetAlbumArtAsync(long id, CancellationToken ct)
    {
        var album = await GetAlbumAsync(id, ct);
        if (album.CoverUrl is not null)
        {
            return new AlbumArt(album.CoverUrl, "deezer");
        }
        return await cache.GetOrAddAsync("art", id.ToString(), Week, async () =>
            await Optional(() => itunes.AlbumArtAsync(album.Artist, album.Title, ct), ct) is { } url
                ? new AlbumArt(url, "itunes")
                : null, ct);
    }

    // Bio and fallback art are extras: a failing source gives null instead of failing the request.
    private static async Task<T?> Optional<T>(Func<Task<T?>> fetch, CancellationToken ct)
    {
        try
        {
            return await fetch();
        }
        catch (Exception ex) when ((ex is HttpRequestException or TaskCanceledException) && !ct.IsCancellationRequested)
        {
            return default;
        }
    }

    private static string Key(string s) => s.Trim().ToLowerInvariant();

    private static string Quote(string s) => $"\"{s.Replace("\"", "", StringComparison.Ordinal)}\"";
}
