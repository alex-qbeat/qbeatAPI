namespace Qbeat.Api;

// IDs are Deezer IDs.
public sealed record ArtistSummary(long Id, string Name, string? ImageUrl);
public sealed record AlbumSummary(long Id, string Title, string Artist, string? CoverUrl);
public sealed record TrackSummary(long Id, string Title, string Artist, long AlbumId, string Album, int DurationSeconds);

public sealed record SearchResult(
    List<ArtistSummary> Artists, List<AlbumSummary> Albums, List<TrackSummary> Tracks);

public sealed record LookupResult(ArtistSummary? Artist, AlbumSummary? Album, TrackSummary? Track);

public sealed record Artist(long Id, string Name, string? ImageUrl, int Fans, int AlbumCount, string? Bio = null);

public sealed record AlbumTrack(int Number, long Id, string Title, int DurationSeconds);

public sealed record Album(
    long Id, string Title, string Artist, string? ReleaseDate, List<string> Genres, string? CoverUrl, List<AlbumTrack> Tracks);

public sealed record AlbumArt(string Url, string Source);
