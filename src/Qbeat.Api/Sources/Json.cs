using System.Text.Json.Nodes;

namespace Qbeat.Api.Sources;

public static class Json
{
    // Not GetFromJsonAsync: iTunes labels its JSON text/javascript, which that method rejects.
    public static async Task<JsonNode> GetJsonAsync(this HttpClient http, string url, CancellationToken ct) =>
        JsonNode.Parse(await http.GetStringAsync(new Uri(url, UriKind.RelativeOrAbsolute), ct))!;

    public static IEnumerable<JsonNode> Items(this JsonNode node, string name) =>
        node[name]?.AsArray().OfType<JsonNode>() ?? [];
}
