namespace Qbeat.Api.Sources;

// Album art fallback when Deezer has no cover.
public sealed class ITunesClient(HttpClient http)
{
    public async Task<string?> AlbumArtAsync(string artist, string album, CancellationToken ct)
    {
        var term = Uri.EscapeDataString($"{artist} {album}");
        var json = await http.GetJsonAsync($"https://itunes.apple.com/search?term={term}&entity=album&limit=1", ct);
        return ((string?)json.Items("results").FirstOrDefault()?["artworkUrl100"])?.Replace("100x100bb", "1000x1000bb");
    }
}
