using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Qbeat.Api;
using Testcontainers.PostgreSql;

namespace Qbeat.Tests;

// Runs the real app against a throwaway Postgres container (needs Docker running).
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"qbeat-{Guid.NewGuid():N}.db");
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18").Build();

    public FakeUpstream Upstream { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Cache", $"Data Source={_dbPath}");
        builder.UseSetting("ConnectionStrings:Qbeat", _postgres.GetConnectionString());
        builder.UseSetting("RateLimit:PerMinute", "10000"); // all test requests share one client IP
        builder.ConfigureTestServices(services =>
        {
            services.ConfigureAll<HttpClientFactoryOptions>(o =>
                o.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = Upstream));
            services.AddAuthentication(TestAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
        });
    }

    public Task InitializeAsync() => _postgres.StartAsync();

    async Task IAsyncLifetime.DisposeAsync() => await _postgres.DisposeAsync();

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); // release the file so it can be deleted
        File.Delete(_dbPath);
    }
}

public sealed class ApiTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    private readonly HttpClient _client;
    private readonly HttpClient _admin;

    public ApiTests(ApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        _admin = factory.CreateClient();
        _admin.DefaultRequestHeaders.Add(TestAuthHandler.Header, "tester");
    }

    [Fact]
    public async Task Search_returns_artists_albums_and_tracks()
    {
        var result = await _client.GetFromJsonAsync<SearchResult>("/search?q=daft+punk");

        Assert.Equal("Daft Punk", result!.Artists.Single().Name);
        Assert.Equal("Discovery", result.Albums.Single().Title);
        Assert.Equal(224, result.Tracks.Single().DurationSeconds);
    }

    [Fact]
    public async Task Search_without_q_is_400()
    {
        var response = await _client.GetAsync(new Uri("/search", UriKind.Relative));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Artist_has_bio_and_image()
    {
        var artist = await _client.GetFromJsonAsync<Artist>($"/artists/{FakeUpstream.ArtistId}");

        Assert.Equal("Daft Punk were a French electronic music duo.", artist!.Bio);
        Assert.Equal("https://img.example/daft.jpg", artist.ImageUrl);
    }

    [Fact]
    public async Task Album_lists_tracks()
    {
        var album = await _client.GetFromJsonAsync<Album>($"/albums/{FakeUpstream.AlbumId}");

        Assert.Equal(["Electro"], album!.Genres);
        Assert.Equal("One More Time", album.Tracks.Single().Title);
    }

    [Fact]
    public async Task Album_art_comes_from_deezer()
    {
        var art = await _client.GetFromJsonAsync<AlbumArt>($"/albums/{FakeUpstream.AlbumId}/art");

        Assert.Equal("deezer", art!.Source);
        Assert.Equal("https://img.example/discovery.jpg", art.Url);
    }

    [Fact]
    public async Task Album_art_falls_back_to_itunes()
    {
        var art = await _client.GetFromJsonAsync<AlbumArt>($"/albums/{FakeUpstream.NoCoverAlbumId}/art");

        Assert.Equal("itunes", art!.Source);
        Assert.Equal("https://img.example/1000x1000bb.jpg", art.Url);
    }

    [Fact]
    public async Task Search_ignores_case_and_whitespace_for_caching()
    {
        await _client.GetStringAsync(new Uri("/search?q=Normalised", UriKind.Relative));
        var calls = _factory.Upstream.Calls;

        await _client.GetStringAsync(new Uri("/search?q=%20normalised%20", UriKind.Relative));

        Assert.Equal(calls, _factory.Upstream.Calls);
    }

    [Fact]
    public async Task Track_by_id()
    {
        var track = await _client.GetFromJsonAsync<TrackSummary>($"/tracks/{FakeUpstream.TrackId}");
        Assert.Equal(FakeUpstream.AlbumId, track!.AlbumId);
    }

    [Fact]
    public async Task Lookup_matches_file_tags()
    {
        var result = await _client.GetFromJsonAsync<LookupResult>("/lookup?artist=Daft%20Punk&album=Discovery&track=Harder");

        Assert.Equal(FakeUpstream.ArtistId, result!.Artist!.Id);
        Assert.Equal(FakeUpstream.AlbumId, result.Album!.Id);
        Assert.Equal(FakeUpstream.TrackId, result.Track!.Id);
    }

    [Fact]
    public async Task Unknown_id_is_404()
    {
        var response = await _client.GetAsync(new Uri($"/artists/{FakeUpstream.MissingId}", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Repeat_requests_are_served_from_cache()
    {
        await _client.GetStringAsync(new Uri("/search?q=cached", UriKind.Relative));
        var calls = _factory.Upstream.Calls;

        await _client.GetStringAsync(new Uri("/search?q=cached", UriKind.Relative));

        Assert.Equal(calls, _factory.Upstream.Calls);
    }

    [Fact]
    public async Task Cache_endpoints_require_auth()
    {
        var anonymous = await _client.GetAsync(new Uri("/cache/stats", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var stats = await _admin.GetFromJsonAsync<CacheStats>("/cache/stats");
        Assert.NotNull(stats);
    }

    [Fact]
    public async Task Clearing_cache_forces_a_refetch()
    {
        await _client.GetStringAsync(new Uri("/search?q=cleared", UriKind.Relative));
        var cleared = await _admin.DeleteAsync(new Uri("/cache", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NoContent, cleared.StatusCode);
        var calls = _factory.Upstream.Calls;

        await _client.GetStringAsync(new Uri("/search?q=cleared", UriKind.Relative));

        Assert.True(_factory.Upstream.Calls > calls);
    }

    [Fact]
    public async Task Health_is_healthy()
    {
        Assert.Equal("Healthy", await _client.GetStringAsync(new Uri("/health", UriKind.Relative)));
    }
}
