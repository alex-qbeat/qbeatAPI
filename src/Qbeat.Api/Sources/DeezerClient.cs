using System.Net;
using System.Text.Json.Nodes;

namespace Qbeat.Api.Sources;

// Primary source: search, artists, albums, tracks, images. https://developers.deezer.com/api
public sealed class DeezerClient(HttpClient http)
{
    public Task<List<ArtistSummary>> SearchArtistsAsync(string query, CancellationToken ct) =>
        SearchAsync("artist", query, ToArtistSummary, ct);

    public Task<List<AlbumSummary>> SearchAlbumsAsync(string query, CancellationToken ct) =>
        SearchAsync("album", query, ToAlbumSummary, ct);

    public Task<List<TrackSummary>> SearchTracksAsync(string query, CancellationToken ct) =>
        SearchAsync("track", query, ToTrackSummary, ct);

    public async Task<Artist> GetArtistAsync(long id, CancellationToken ct)
    {
        var a = await GetAsync($"artist/{id}", ct);
        return new Artist(
            (long)a["id"]!,
            (string)a["name"]!,
            (string?)a["picture_xl"],
            (int?)a["nb_fan"] ?? 0,
            (int?)a["nb_album"] ?? 0);
    }

    public async Task<Album> GetAlbumAsync(long id, CancellationToken ct)
    {
        var a = await GetAsync($"album/{id}", ct);
        var tracks = a["tracks"]!.Items("data")
            .Select((t, i) => new AlbumTrack(i + 1, (long)t["id"]!, (string)t["title"]!, (int)t["duration"]!));
        return new Album(
            (long)a["id"]!,
            (string)a["title"]!,
            (string)a["artist"]!["name"]!,
            (string?)a["release_date"],
            [.. a["genres"]?.Items("data").Select(g => (string)g["name"]!) ?? []],
            (string?)a["cover_xl"],
            [.. tracks]);
    }

    public async Task<TrackSummary> GetTrackAsync(long id, CancellationToken ct) =>
        ToTrackSummary(await GetAsync($"track/{id}", ct));

    private async Task<List<T>> SearchAsync<T>(string type, string query, Func<JsonNode, T> map, CancellationToken ct)
    {
        var json = await GetAsync($"search/{type}?q={Uri.EscapeDataString(query)}&limit=5", ct);
        return [.. json.Items("data").Select(map)];
    }

    // Deezer reports errors as HTTP 200 with an "error" object.
    private async Task<JsonNode> GetAsync(string url, CancellationToken ct)
    {
        var json = await http.GetJsonAsync(url, ct);
        if (json["error"] is { } error)
        {
            var status = (int?)error["code"] switch
            {
                800 => HttpStatusCode.NotFound,
                4 => HttpStatusCode.TooManyRequests,
                _ => HttpStatusCode.BadGateway,
            };
            throw new HttpRequestException($"Deezer: {(string?)error["message"]}", null, status);
        }
        return json;
    }

    private static ArtistSummary ToArtistSummary(JsonNode a) =>
        new((long)a["id"]!, (string)a["name"]!, (string?)a["picture_xl"]);

    private static AlbumSummary ToAlbumSummary(JsonNode a) =>
        new((long)a["id"]!, (string)a["title"]!, (string)a["artist"]!["name"]!, (string?)a["cover_xl"]);

    private static TrackSummary ToTrackSummary(JsonNode t) =>
        new((long)t["id"]!, (string)t["title"]!, (string)t["artist"]!["name"]!,
            (long)t["album"]!["id"]!, (string)t["album"]!["title"]!, (int)t["duration"]!);
}
