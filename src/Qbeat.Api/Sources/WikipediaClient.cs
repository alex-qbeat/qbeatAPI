using System.Net;
using System.Text.RegularExpressions;

namespace Qbeat.Api.Sources;

public sealed partial class WikipediaClient(HttpClient http)
{
    // Name alone often hits an album or a disambiguation page, so try qualified titles too.
    public async Task<string?> BioAsync(string artist, CancellationToken ct)
    {
        foreach (var title in new[] { artist, $"{artist} (band)", $"{artist} (musician)", $"{artist} (singer)" })
        {
            var url = $"https://en.wikipedia.org/api/rest_v1/page/summary/{Uri.EscapeDataString(title.Replace(' ', '_'))}";
            try
            {
                var page = await http.GetJsonAsync(url, ct);
                if ((string?)page["type"] == "standard" && MusicDescription().IsMatch((string?)page["description"] ?? ""))
                {
                    return (string?)page["extract"];
                }
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
            }
        }
        return null;
    }

    [GeneratedRegex(@"\b(band|musician|singer|rapper|duo|group|DJ|producer|composer|songwriter|artist)\b", RegexOptions.IgnoreCase)]
    private static partial Regex MusicDescription();
}
