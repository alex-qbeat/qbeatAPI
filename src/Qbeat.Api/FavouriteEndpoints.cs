using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Qbeat.Api;

public sealed record FavouriteItem(FavouriteKind Kind, long Id, DateTimeOffset AddedAt);

// No accounts yet: the app identifies itself with a random per-install ID in this header.
public static class FavouriteEndpoints
{
    public const string DeviceHeader = "X-Device-Id";

    public static void MapFavourites(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/me/favourites").WithTags("Favourites");

        group.MapGet("/", async Task<Results<Ok<List<FavouriteItem>>, ValidationProblem>> (
            [FromHeader(Name = DeviceHeader)] string? deviceId, string? kind, QbeatDb db, CancellationToken ct) =>
        {
            if (!IsValid(deviceId))
            {
                return InvalidDevice();
            }
            FavouriteKind? filter = null;
            if (kind is not null)
            {
                if (!TryParseKind(kind, out var parsed))
                {
                    return InvalidKind();
                }
                filter = parsed;
            }
            return TypedResults.Ok(await db.Favourites
                .Where(f => f.UserId == deviceId && (filter == null || f.Kind == filter))
                .OrderByDescending(f => f.AddedAt)
                .Select(f => new FavouriteItem(f.Kind, f.ItemId, f.AddedAt))
                .ToListAsync(ct));
        });

        // Idempotent: adding an existing favourite is a no-op.
        group.MapPut("/{kind}/{id:long}", async Task<Results<NoContent, ValidationProblem>> (
            [FromHeader(Name = DeviceHeader)] string? deviceId, string kind, long id,
            QbeatDb db, TimeProvider clock, CancellationToken ct) =>
        {
            if (!IsValid(deviceId))
            {
                return InvalidDevice();
            }
            if (!TryParseKind(kind, out var parsed))
            {
                return InvalidKind();
            }
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "Favourites" ("UserId", "Kind", "ItemId", "AddedAt")
                VALUES ({deviceId}, {parsed.ToString()}, {id}, {clock.GetUtcNow()})
                ON CONFLICT DO NOTHING
                """, ct);
            return TypedResults.NoContent();
        });

        group.MapDelete("/{kind}/{id:long}", async Task<Results<NoContent, ValidationProblem>> (
            [FromHeader(Name = DeviceHeader)] string? deviceId, string kind, long id,
            QbeatDb db, CancellationToken ct) =>
        {
            if (!IsValid(deviceId))
            {
                return InvalidDevice();
            }
            if (!TryParseKind(kind, out var parsed))
            {
                return InvalidKind();
            }
            await db.Favourites
                .Where(f => f.UserId == deviceId && f.Kind == parsed && f.ItemId == id)
                .ExecuteDeleteAsync(ct);
            return TypedResults.NoContent();
        });
    }

    // Default enum binding is case-sensitive and accepts numbers ("7"), so match names only.
    private static bool TryParseKind(string value, out FavouriteKind kind)
    {
        foreach (var candidate in Enum.GetValues<FavouriteKind>())
        {
            if (string.Equals(candidate.ToString(), value, StringComparison.OrdinalIgnoreCase))
            {
                kind = candidate;
                return true;
            }
        }
        kind = default;
        return false;
    }

    private static bool IsValid([NotNullWhen(true)] string? deviceId) =>
        deviceId is { Length: > 0 and <= 100 };

    private static ValidationProblem InvalidDevice() =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [DeviceHeader] = ["Required, max 100 characters."] });

    private static ValidationProblem InvalidKind() =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["kind"] = ["Must be artist, album or track."] });
}
