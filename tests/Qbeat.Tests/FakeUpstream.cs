using System.Net;
using System.Text;

namespace Qbeat.Tests;

// Canned responses for every upstream source, so tests never touch the network.
public sealed class FakeUpstream : HttpMessageHandler
{
    public const long ArtistId = 27;
    public const long AlbumId = 302127;
    public const long NoCoverAlbumId = 999;
    public const long TrackId = 3135556;
    public const long MissingId = 404;

    private const string ArtistJson = """{"id":27,"name":"Daft Punk","picture_xl":"https://img.example/daft.jpg","nb_fan":100,"nb_album":20}""";
    private const string AlbumJson = """{"id":302127,"title":"Discovery","cover_xl":"https://img.example/discovery.jpg","artist":{"id":27,"name":"Daft Punk"}}""";
    private const string TrackJson = """{"id":3135556,"title":"Harder, Better, Faster, Stronger","duration":224,"artist":{"id":27,"name":"Daft Punk"},"album":{"id":302127,"title":"Discovery"}}""";

    private int _calls;
    public int Calls => _calls;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Interlocked.Increment(ref _calls);
        var (status, body) = Respond(request.RequestUri!);
        return Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        });
    }

    private static (HttpStatusCode, string) Respond(Uri url) => (url.Host, url.AbsolutePath) switch
    {
        // Deezer signals "not found" as 200 + error object.
        ("api.deezer.com", "/artist/404") => Ok("""{"error":{"type":"DataException","message":"no data","code":800}}"""),
        ("api.deezer.com", "/search/artist") => Ok($$"""{"data":[{{ArtistJson}}]}"""),
        ("api.deezer.com", "/search/album") => Ok($$"""{"data":[{{AlbumJson}}]}"""),
        ("api.deezer.com", "/search/track") => Ok($$"""{"data":[{{TrackJson}}]}"""),
        ("api.deezer.com", "/artist/27") => Ok(ArtistJson),
        ("api.deezer.com", "/album/302127") => Ok("""
            {"id":302127,"title":"Discovery","release_date":"2001-03-12","cover_xl":"https://img.example/discovery.jpg",
             "genres":{"data":[{"name":"Electro"}]},"artist":{"name":"Daft Punk"},
             "tracks":{"data":[{"id":3135553,"title":"One More Time","duration":320}]}}
            """),
        ("api.deezer.com", "/album/999") => Ok("""{"id":999,"title":"Rare","cover_xl":null,"artist":{"name":"Daft Punk"},"tracks":{"data":[]}}"""),
        ("api.deezer.com", "/track/3135556") => Ok(TrackJson),
        ("en.wikipedia.org", "/api/rest_v1/page/summary/Daft_Punk") =>
            Ok("""{"type":"standard","description":"French electronic music duo","extract":"Daft Punk were a French electronic music duo."}"""),
        ("itunes.apple.com", _) => Ok("""{"results":[{"artworkUrl100":"https://img.example/100x100bb.jpg"}]}"""),
        _ => (HttpStatusCode.NotFound, "{}"),
    };

    private static (HttpStatusCode, string) Ok(string body) => (HttpStatusCode.OK, body);
}
