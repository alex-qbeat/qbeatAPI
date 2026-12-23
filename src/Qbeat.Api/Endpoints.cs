using System.Net;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Qbeat.Api;

public static class Endpoints
{
    public static void MapQbeat(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("").WithTags("Music").AddEndpointFilter(UpstreamErrors);

        api.MapGet("/search", async Task<Results<Ok<SearchResult>, ValidationProblem>> (
            string? q, MusicService music, CancellationToken ct) =>
            string.IsNullOrWhiteSpace(q)
                ? Required("q")
                : TypedResults.Ok(await music.SearchAsync(q, ct)));

        api.MapGet("/lookup", async Task<Results<Ok<LookupResult>, ValidationProblem>> (
            string? artist, string? album, string? track, MusicService music, CancellationToken ct) =>
            string.IsNullOrWhiteSpace(artist)
                ? Required("artist")
                : TypedResults.Ok(await music.LookupAsync(artist, album, track, ct)));

        api.MapGet("/artists/{id:long}", async (long id, MusicService music, CancellationToken ct) =>
            TypedResults.Ok(await music.GetArtistAsync(id, ct)));

        api.MapGet("/albums/{id:long}", async (long id, MusicService music, CancellationToken ct) =>
            TypedResults.Ok(await music.GetAlbumAsync(id, ct)));

        api.MapGet("/albums/{id:long}/art", async Task<Results<Ok<AlbumArt>, NotFound>> (
            long id, MusicService music, CancellationToken ct) =>
            await music.GetAlbumArtAsync(id, ct) is { } art
                ? TypedResults.Ok(art)
                : TypedResults.NotFound());

        api.MapGet("/tracks/{id:long}", async (long id, MusicService music, CancellationToken ct) =>
            TypedResults.Ok(await music.GetTrackAsync(id, ct)));

        var admin = app.MapGroup("/cache").WithTags("Cache").RequireAuthorization();

        admin.MapGet("/stats", async (Cache cache, CancellationToken ct) =>
            TypedResults.Ok(await cache.StatsAsync(ct)));

        admin.MapDelete("/", async (Cache cache, CancellationToken ct) =>
        {
            await cache.ClearAsync(ct);
            return TypedResults.NoContent();
        });
    }

    private static ValidationProblem Required(string field) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = ["Required."] });

    // Upstream 404 -> 404; any other upstream failure -> 502.
    private static async ValueTask<object?> UpstreamErrors(
        EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return TypedResults.NotFound();
        }
        catch (HttpRequestException ex)
        {
            context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Upstream")
                .LogWarning(ex, "Upstream failed: {Status} {Path}", ex.StatusCode, context.HttpContext.Request.Path);
            return TypedResults.Problem("Upstream source unavailable.", statusCode: StatusCodes.Status502BadGateway);
        }
    }
}
