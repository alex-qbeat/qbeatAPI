# QbeatAPI

Metadata backend for the **Qbeat** iOS music app. It gives the app artist info, album info,
album art and track details from free public sources, and caches the results locally.

- **Stack:** .NET 10, C#, ASP.NET Core minimal APIs, EF Core + SQLite, xUnit
- **Sources:** Deezer, iTunes Search, Wikipedia (no API keys needed)
- **Auth:** read endpoints are public; only the `/cache` admin endpoints need a JWT

---

## Contents

1. [Quick start](#quick-start)
2. [Endpoints](#endpoints)
3. [Data sources](#data-sources)
4. [How it works](#how-it-works)
5. [Project structure](#project-structure)
6. [Configuration](#configuration)
7. [Testing](#testing)
8. [Docker](#docker)
9. [Using it from the iOS app](#using-it-from-the-ios-app)
10. [Common tasks](#common-tasks)
11. [Troubleshooting](#troubleshooting)
12. [Known limitations](#known-limitations)

---

## Quick start

**Requirements:** the [.NET 10 SDK](https://dotnet.microsoft.com/download). An IDE is optional
(Rider, or VS Code with C# Dev Kit). Docker is only needed to run the container.

```bash
brew install --cask dotnet-sdk      # install the SDK
dotnet --list-sdks                  # check: 10.0.x

git clone <repo> && cd QbeatAPI
dotnet run --project src/Qbeat.Api  # → http://localhost:5090
```

Then, in another terminal:

```bash
curl "localhost:5090/health"                    # Healthy
curl "localhost:5090/search?q=daft+punk"
curl "localhost:5090/albums/302127/art"
```

> **Only a newer SDK installed (e.g. 11)?** Prefix commands with `DOTNET_ROLL_FORWARD=Major`,
> e.g. `DOTNET_ROLL_FORWARD=Major dotnet run --project src/Qbeat.Api`.

| Command | What it does | Xcode equivalent |
|---|---|---|
| `dotnet build` | Compile | ⌘B |
| `dotnet run --project src/Qbeat.Api` | Run the API | ⌘R |
| `dotnet watch --project src/Qbeat.Api` | Run and restart on save | — |
| `dotnet test` | Run tests | ⌘U |
| `dotnet format` | Format code | — |
| Ctrl+C | Stop | ⌘. |

---

## Endpoints

All IDs are **Deezer IDs** (integers). All responses are JSON. Errors use the standard
[Problem Details](https://www.rfc-editor.org/rfc/rfc9457) format.

| Method | Route | Returns |
|---|---|---|
| GET | `/search?q=` | Matching artists, albums and tracks (5 of each) |
| GET | `/lookup?artist=&album=&track=` | Best match for local file tags (`album`, `track` optional) |
| GET | `/artists/{id}` | Artist with image, fan count, album count, bio |
| GET | `/albums/{id}` | Album with release date, genres, cover, track list |
| GET | `/albums/{id}/art` | Album art URL and its source |
| GET | `/tracks/{id}` | Track with artist, album and duration |
| GET | `/cache/stats` | Cache entry counts (**JWT required**) |
| DELETE | `/cache` | Clear the cache (**JWT required**) |
| GET | `/health` | `Healthy` if the app and database are OK |
| GET | `/openapi/v1.json` | OpenAPI spec (Development only) |

### Examples

**Search**: `GET /search?q=daft punk`
```json
{
  "artists": [{ "id": 27, "name": "Daft Punk", "imageUrl": "https://cdn-images.dzcdn.net/..." }],
  "albums":  [{ "id": 302127, "title": "Discovery", "artist": "Daft Punk", "coverUrl": "https://..." }],
  "tracks":  [{ "id": 3135556, "title": "Harder, Better, Faster, Stronger", "artist": "Daft Punk",
                "albumId": 302127, "album": "Discovery", "durationSeconds": 226 }]
}
```

**Lookup**: `GET /lookup?artist=Radiohead&album=OK Computer&track=Airbag`
Use this to match songs in the user's library (from file tags) to IDs.
```json
{
  "artist": { "id": 399, "name": "Radiohead", "imageUrl": "..." },
  "album":  { "id": 14879699, "title": "OK Computer", "artist": "Radiohead", "coverUrl": "..." },
  "track":  { "id": ..., "title": "Airbag", "artist": "Radiohead", "albumId": 14879699, ... }
}
```
Any part can be `null` if no match is found.

**Artist**: `GET /artists/27`
```json
{
  "id": 27, "name": "Daft Punk", "imageUrl": "https://...",
  "fans": 5261719, "albumCount": 39,
  "bio": "Daft Punk were a French electronic music duo formed in 1993 in Paris..."
}
```

**Album**: `GET /albums/302127`
```json
{
  "id": 302127, "title": "Discovery", "artist": "Daft Punk", "releaseDate": "2001-03-07",
  "genres": ["Electro"], "coverUrl": "https://...",
  "tracks": [{ "number": 1, "id": 3135553, "title": "One More Time", "durationSeconds": 320 }]
}
```

**Album art**: `GET /albums/302127/art`
```json
{ "url": "https://cdn-images.dzcdn.net/images/cover/.../1000x1000-000000-80-0-0.jpg", "source": "deezer" }
```
`source` is `deezer` or `itunes`. Images are about 1000×1000. The API returns **URLs only**;
the app downloads the image directly.

### Status codes

| Code | Meaning |
|---|---|
| 200 | OK |
| 400 | Missing required parameter (`q` for search, `artist` for lookup) |
| 401 | `/cache` called without a valid JWT |
| 404 | Unknown ID, or no album art anywhere |
| 429 | More than 60 requests per minute from one IP |
| 502 | An upstream source (Deezer) failed; retry later |

---

## Data sources

| Data | Source | Notes |
|---|---|---|
| Search, artists, albums, tracks, images | [Deezer API](https://developers.deezer.com/api) | No key. Limit about 50 requests per 5 s per IP. |
| Album art fallback | [iTunes Search API](https://performance-partners.apple.com/search-api) | No key. Used only when Deezer has no cover. |
| Artist bio | [Wikipedia REST API](https://en.wikipedia.org/api/rest_v1/) | No key. Asks for a contact in the User-Agent. |

The bio and fallback art are **optional**: if Wikipedia or iTunes fails, the field is `null`
and the request still succeeds. If **Deezer** fails, the request returns 502.

---

## How it works

### Request flow

```
iOS app
  │  GET /artists/27
  ▼
Program.cs pipeline      error handling → rate limiter → auth
  ▼
Endpoints.cs             picks the route, validates input, maps errors to 404/502
  ▼
MusicService.cs          decides what to fetch and combine (Deezer artist + Wikipedia bio)
  ▼
Cache.cs                 fresh copy in SQLite? return it : fetch, save, return
  ▼
Sources/*Client.cs       calls the external API and converts its JSON to our models
  ▼
Deezer / iTunes / Wikipedia
```

### Caching

Every lookup goes through `Cache.GetOrAddAsync(kind, key, ttl, fetch)`:

- The cache is one SQLite table (`qbeat.db`). Each row is a key such as `album:302127`,
  the JSON result and an expiry time.
- **Lifetimes:** search results 1 day; artists, albums, tracks, lookups and art 7 days.
- Search and lookup keys are trimmed and lower-cased, so `" Daft Punk"` and `"daft punk"` share one entry.
- `CachePurger` runs in the background every hour and deletes expired rows.
- The cache is disposable. Deleting `qbeat.db` is always safe, and it is recreated on startup.

### Rate limiting

Incoming requests are limited to **60 per minute per IP** (`Program.cs`). Over the limit, the client gets 429.

### Errors

- Deezer returns errors as HTTP 200 with an `error` object. `DeezerClient` turns them into
  exceptions (`800` → not found, `4` → quota exceeded).
- `Endpoints.UpstreamErrors` converts an upstream not-found into **404** and other upstream
  failures into **502**, and logs the failure as a warning.

---

## Project structure

```
QbeatAPI/
├── QbeatAPI.slnx               solution: lists the projects (like .xcworkspace)
├── global.json                 pins the .NET SDK version
├── Directory.Build.props       shared build settings (like .xcconfig)
├── Directory.Packages.props    all NuGet package versions
├── .editorconfig               code style (used by `dotnet format`)
├── Dockerfile, compose.yaml    container build and run
│
├── src/Qbeat.Api/
│   ├── Program.cs              startup: registers services and the request pipeline
│   ├── Endpoints.cs            HTTP routes
│   ├── MusicService.cs         logic: combines sources, applies caching
│   ├── Models.cs               response shapes (the JSON the app receives)
│   ├── Cache.cs                SQLite cache (entity, DbContext, Cache class)
│   ├── CachePurger.cs          hourly background cleanup
│   ├── Sources/
│   │   ├── DeezerClient.cs     main data source
│   │   ├── ITunesClient.cs     album art fallback
│   │   ├── WikipediaClient.cs  artist bios
│   │   └── Json.cs             small JSON helpers
│   ├── appsettings.json        configuration
│   └── Properties/launchSettings.json   local port (5090)
│
└── tests/Qbeat.Tests/
    ├── ApiTests.cs             end-to-end tests of every endpoint
    ├── FakeUpstream.cs         canned Deezer, iTunes and Wikipedia responses
    └── TestAuthHandler.cs      fake login for /cache tests
```

**Suggested reading order:** `Program.cs` → `Endpoints.cs` → `MusicService.cs` →
`Cache.cs` → `Sources/DeezerClient.cs` → `tests/Qbeat.Tests/ApiTests.cs`.

### Key concepts (for iOS developers)

| C# / ASP.NET | Swift / iOS analogy |
|---|---|
| `Program.cs` | `@main App` / `didFinishLaunching` |
| `app.MapGet(...)` route | A button and its action closure |
| Dependency injection (`services.Add...`) | A composition root that passes dependencies into `init` |
| Scoped service (one per request) | A new view model per screen |
| `record` | An immutable `struct` with generated `==` |
| `Task<T>`, `async`/`await` | `async` functions |
| `CancellationToken` | Task cancellation |
| LINQ (`Select`, `Where`) | `map`, `filter` |
| EF Core `DbContext` | Core Data / SwiftData context |
| `BackgroundService` | A long-running background task |
| `appsettings.json` | `Info.plist` and `.xcconfig` |
| NuGet / `.csproj` | SwiftPM / `Package.swift` |

---

## Configuration

`src/Qbeat.Api/appsettings.json`:

| Key | Default | Purpose |
|---|---|---|
| `UserAgent` | `QbeatAPI/1.0 (you@example.com)` | Sent to all sources. **Set a real contact.** Wikipedia asks for it. |
| `ConnectionStrings:Cache` | `Data Source=qbeat.db` | SQLite cache file |
| `Cache:PurgeIntervalMinutes` | `60` | How often expired entries are deleted |

Any value can be overridden with an environment variable, using `__` for `:`:

```bash
UserAgent="QbeatAPI/1.0 (me@mail.com)" dotnet run --project src/Qbeat.Api
ConnectionStrings__Cache="Data Source=/tmp/q.db" dotnet run --project src/Qbeat.Api
```

`appsettings.Development.json` turns on debug logging when running locally.

### Admin JWT (for `/cache`)

```bash
dotnet user-jwts create --project src/Qbeat.Api      # prints a token
curl -H "Authorization: Bearer <token>" localhost:5090/cache/stats
curl -X DELETE -H "Authorization: Bearer <token>" localhost:5090/cache
```

`user-jwts` is for local development only. Production needs a real identity provider.

---

## Testing

```bash
dotnet test                                    # all tests
dotnet test --filter Album_art                 # tests whose name contains "Album_art"
```

- `ApiTests` starts the full app in memory with `WebApplicationFactory` and calls it over HTTP.
- `FakeUpstream` replaces every outgoing HTTP call with canned JSON, so tests are **offline,
  fast and repeatable**. Each test run uses its own temporary SQLite file.
- `TestAuthHandler` treats a request as logged in when it has an `X-Test-User` header.

**Adding a test:** add canned responses to `FakeUpstream.Respond` if needed, then add a `[Fact]`
to `ApiTests` that calls the endpoint with `_client` (anonymous) or `_admin` (logged in).

**Manual testing:** use `curl`, the endpoints in Rider or VS Code, or open
`http://localhost:5090/openapi/v1.json` in a tool such as Bruno or Postman.

---

## Docker

The `Dockerfile` builds a release image containing .NET 10, so the host only needs Docker.

```bash
docker compose up --build        # → http://localhost:8080/search?q=daft+punk
docker compose logs -f           # follow logs
docker compose down              # stop (the cache volume is kept)
```

- **Multi-stage build:** compiles with the SDK image, then ships only the smaller runtime image.
- Runs as a non-root user and listens on port **8080**.
- The SQLite cache lives in the `cache` volume (`/data`), so it survives restarts.
- Set `UserAgent` in `compose.yaml`.

---

## Using it from the iOS app

| Where the app runs | Base URL |
|---|---|
| Simulator | `http://localhost:5090` |
| Physical iPhone (same Wi-Fi) | `http://<your-mac-ip>:5090`. Run with `--urls http://0.0.0.0:5090`. |
| Production | `https://<your-host>` |

For local plain `http` on a device, add an App Transport Security exception in the iOS app
(development builds only).

Matching `Codable` models:

```swift
struct AlbumArt: Codable { let url: URL; let source: String }

struct Album: Codable {
    let id: Int
    let title, artist: String
    let releaseDate: String?
    let genres: [String]
    let coverUrl: URL?
    let tracks: [AlbumTrack]
}

struct AlbumTrack: Codable { let number, id: Int; let title: String; let durationSeconds: Int }
```

Typical flow for a local library:
1. `GET /lookup?artist=…&album=…` using the file's tags, then store the returned IDs.
2. `GET /albums/{id}/art` to get the cover URL, and load it with `AsyncImage` or your image cache.
3. `GET /artists/{id}` for the artist screen.

---

## Common tasks

| Task | Where |
|---|---|
| Add a field to a response | `Models.cs`, plus the mapping in `Sources/DeezerClient.cs` |
| Add an endpoint | `Endpoints.cs`, plus a method in `MusicService.cs` and a test |
| Add a data source | New `Sources/XClient.cs`, register it with `AddHttpClient<XClient>()` in `Program.cs`, use it in `MusicService.cs` |
| Change cache lifetimes | `Day` / `Week` in `MusicService.cs` |
| Change the rate limit | `AddRateLimiter` in `Program.cs` |
| Add a NuGet package | Version in `Directory.Packages.props`, then `<PackageReference Include="..."/>` in the `.csproj` |

After changing a model shape, delete `qbeat.db` (or call `DELETE /cache`) so old cached JSON
isn't served.

---

## Troubleshooting

| Problem | Fix |
|---|---|
| `address already in use` on start | Another instance is running: `lsof -ti :5090 \| xargs kill` |
| `A compatible .NET SDK was not found` | Install .NET 10, or prefix commands with `DOTNET_ROLL_FORWARD=Major` |
| `502 Bad Gateway` | Deezer failed or rate limited you. The console shows `Upstream failed: <status>`. Wait and retry. |
| Missing bio or old data after a code change | Clear the cache: delete `src/Qbeat.Api/qbeat.db` |
| `429 Too Many Requests` | Over 60 requests per minute from your IP; wait a minute |
| `401` on `/cache` | Create a token with `dotnet user-jwts create` |
| Restore fails with `NU1903` (vulnerable package) | Pin a fixed version in `Directory.Packages.props`. Warnings are treated as errors. |

---

## Known limitations

- **Failed optional lookups are cached.** If Wikipedia or iTunes is down, `bio` or art is
  `null` for up to 7 days (clear the cache to retry).
- **Bios** come only from English Wikipedia, matched by artist name, so they can be missing or rarely wrong.
- **`/lookup`** relies on Deezer search, which is fuzzy. Check results with messy tags.
- **Rate limiting by IP** sees only the proxy's IP when deployed behind one. Add forwarded-headers middleware then.
- **SQLite** suits a single instance. Several instances would need a shared cache (Postgres or Redis).
- Deezer IDs are Deezer-specific. Add MusicBrainz enrichment later if you need canonical IDs.
