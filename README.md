# QbeatAPI

Backend for the **Qbeat** iOS music app. It gives the app artist info, album info,
album art and track details from free public sources (cached locally), and stores each
user's favourites in Postgres.

- **Stack:** .NET 10, C#, ASP.NET Core minimal APIs, EF Core (Postgres + SQLite), xUnit, Testcontainers
- **Sources:** Deezer, iTunes Search, Wikipedia (no API keys needed)
- **Users:** no accounts yet; the app identifies itself with an anonymous `X-Device-Id` header
- **Auth:** music endpoints are public; only the `/cache` admin endpoints need a JWT

---

## Contents

1. [Quick start](#quick-start)
2. [Endpoints](#endpoints)
3. [Data sources](#data-sources)
4. [How it works](#how-it-works)
5. [Databases](#databases)
6. [Project structure](#project-structure)
7. [Configuration](#configuration)
8. [Testing](#testing)
9. [Docker](#docker)
10. [Using it from the iOS app](#using-it-from-the-ios-app)
11. [Common tasks](#common-tasks)
12. [Troubleshooting](#troubleshooting)
13. [Known limitations](#known-limitations)

---

## Quick start

**Requirements:**
- the [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Docker](https://www.docker.com/products/docker-desktop/), which runs Postgres locally and in tests
- an IDE (optional): Rider, or VS Code with C# Dev Kit

```bash
brew install --cask dotnet-sdk      # install the SDK
dotnet --list-sdks                  # check: 10.0.x

git clone https://github.com/alex-qbeat/qbeatAPI.git && cd qbeatAPI
dotnet tool restore                 # installs dotnet-ef (pinned in dotnet-tools.json)
docker compose up -d db             # start Postgres in the background
dotnet run --project src/Qbeat.Api  # → http://localhost:5090 (applies DB migrations on start)
```

Then, in another terminal:

```bash
curl "localhost:5090/health"                    # Healthy
curl "localhost:5090/search?q=daft+punk"
curl "localhost:5090/albums/302127/art"
curl -X PUT -H "X-Device-Id: my-phone" "localhost:5090/me/favourites/album/302127"
curl -H "X-Device-Id: my-phone" "localhost:5090/me/favourites"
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
| `docker compose up -d db` / `docker compose stop db` | Start / stop Postgres | — |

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
| GET | `/me/favourites[?kind=]` | This device's favourites, newest first (**`X-Device-Id` required**) |
| PUT | `/me/favourites/{kind}/{id}` | Add a favourite; `kind` is `artist`, `album` or `track`, case-insensitive (**`X-Device-Id`**) |
| DELETE | `/me/favourites/{kind}/{id}` | Remove a favourite (**`X-Device-Id`**) |
| GET | `/cache/stats` | Cache entry counts (**JWT required**) |
| DELETE | `/cache` | Clear the cache (**JWT required**) |
| GET | `/health` | `Healthy` if the app and both databases are OK |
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

**Favourites**: identified by the `X-Device-Id` header (see [Databases](#databases)).
```bash
curl -X PUT    -H "X-Device-Id: my-phone" localhost:5090/me/favourites/album/302127   # 204
curl -X PUT    -H "X-Device-Id: my-phone" localhost:5090/me/favourites/artist/27      # 204
curl           -H "X-Device-Id: my-phone" localhost:5090/me/favourites
curl           -H "X-Device-Id: my-phone" "localhost:5090/me/favourites?kind=album"
curl -X DELETE -H "X-Device-Id: my-phone" localhost:5090/me/favourites/album/302127   # 204
```
```json
[
  { "kind": "artist", "id": 27,     "addedAt": "2026-12-27T16:20:05.12+00:00" },
  { "kind": "album",  "id": 302127, "addedAt": "2026-12-27T16:20:01.48+00:00" }
]
```
- `PUT` and `DELETE` are **idempotent**: adding an existing favourite or removing a missing one
  still returns 204.
- Favourites hold only IDs. The app fetches details with `/artists/{id}`, `/albums/{id}` and
  `/tracks/{id}`, which are cached.
- IDs aren't checked against Deezer, so the app should only send IDs it got from this API.

### Status codes

| Code | Meaning |
|---|---|
| 200 | OK |
| 400 | Missing required parameter (`q` for search, `artist` for lookup), missing or too long `X-Device-Id`, or unknown favourite `kind` |
| 401 | `/cache` called without a valid JWT |
| 404 | Unknown ID, or no album art anywhere |
| 429 | More than 60 requests per minute from one IP (configurable) |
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

Incoming requests are limited to **60 per minute per IP** (`RateLimit:PerMinute`). Over the limit, the client gets 429.

### Errors

- Deezer returns errors as HTTP 200 with an `error` object. `DeezerClient` turns them into
  exceptions (`800` → not found, `4` → quota exceeded).
- `Endpoints.UpstreamErrors` converts an upstream not-found into **404** and other upstream
  failures into **502**, and logs the failure as a warning.

---

## Databases

QbeatAPI uses **two databases**, because the data in them has very different value:

| | Cache | User data |
|---|---|---|
| Engine | SQLite (a file, `qbeat.db`) | **Postgres** (a server, run with Docker) |
| Holds | Copies of Deezer, Wikipedia and iTunes responses | Favourites |
| Code | `Cache.cs` (`CacheDb`) | `QbeatDb.cs`, `FavouriteEndpoints.cs` |
| If lost | Nothing lost; it refills | Users lose their data |
| Schema changes | Delete the file; recreated on start (`EnsureCreated`) | **Migrations** (`Migrations/` folder) |

### Users (for now)

There are no accounts yet. The iOS app generates a random ID once per install, for example
`UUID().uuidString` stored in `UserDefaults`, and sends it on every `/me/...` request:

```
X-Device-Id: 6F1C2A9E-...
```

All favourites are stored against that ID. It's simple, but deleting the app loses the
favourites, and they don't sync between devices. Sign in with Apple can replace it later; only
how `UserId` is obtained changes.

### The `Favourites` table

| Column | Type | Notes |
|---|---|---|
| `UserId` | `varchar(100)` | The device ID |
| `Kind` | `varchar(10)` | `Artist`, `Album` or `Track` |
| `ItemId` | `bigint` | Deezer ID |
| `AddedAt` | `timestamptz` | When it was added (UTC) |

The primary key is (`UserId`, `Kind`, `ItemId`), so the same favourite can't be stored twice.

### Running Postgres locally

```bash
docker compose up -d db                 # start (data kept in the "pgdata" volume)
docker compose stop db                  # stop, keep data
docker compose down -v                  # stop and DELETE all data
docker compose exec db psql -U qbeat    # SQL shell, e.g.  SELECT * FROM "Favourites";
```

Connection details (local development only): host `localhost`, port `5432`, database, user and
password all `qbeat`. Any database GUI works (Rider's Database tool, TablePlus, DBeaver).

### Migrations

A migration is a versioned, generated C# file describing one schema change. The app applies
pending migrations on startup, and Postgres records which ones ran in `__EFMigrationsHistory`.
It's similar to Core Data model versions plus a mapping model.

```bash
dotnet tool restore                                                  # once per machine
dotnet ef migrations add <Name> --project src/Qbeat.Api --context QbeatDb
dotnet ef migrations script --project src/Qbeat.Api --context QbeatDb   # show the SQL
dotnet ef migrations remove --project src/Qbeat.Api --context QbeatDb   # undo the last, if not applied
```

**Workflow for a schema change:**
1. Change the entity or `OnModelCreating` in `QbeatDb.cs`.
2. Run `dotnet ef migrations add DescribeTheChange ...`.
3. Read the generated file and the SQL (`migrations script`).
4. Run the app; it applies the migration.
5. Commit the code and the migration together.

Never edit a migration that has already been applied anywhere else; add a new one instead.

---

## Project structure

```
QbeatAPI/
├── QbeatAPI.slnx               solution: lists the projects (like .xcworkspace)
├── global.json                 pins the .NET SDK version
├── Directory.Build.props       shared build settings (like .xcconfig)
├── Directory.Packages.props    all NuGet package versions
├── dotnet-tools.json           pinned CLI tools (dotnet-ef)
├── .editorconfig               code style (used by `dotnet format`)
├── Dockerfile, compose.yaml    container build and run (API + Postgres)
│
├── src/Qbeat.Api/
│   ├── Program.cs              startup: registers services and the request pipeline
│   ├── Endpoints.cs            HTTP routes
│   ├── MusicService.cs         logic: combines sources, applies caching
│   ├── Models.cs               response shapes (the JSON the app receives)
│   ├── Cache.cs                SQLite cache (entity, DbContext, Cache class)
│   ├── CachePurger.cs          hourly background cleanup
│   ├── QbeatDb.cs              Postgres user data (Favourite entity, DbContext)
│   ├── FavouriteEndpoints.cs   /me/favourites routes
│   ├── Migrations/             generated schema history for QbeatDb (don't hand-edit)
│   ├── Sources/
│   │   ├── DeezerClient.cs     main data source
│   │   ├── ITunesClient.cs     album art fallback
│   │   ├── WikipediaClient.cs  artist bios
│   │   └── Json.cs             small JSON helpers
│   ├── appsettings.json        configuration
│   ├── appsettings.Development.json     local Postgres connection, debug logging
│   └── Properties/launchSettings.json   local port (5090)
│
└── tests/Qbeat.Tests/
    ├── ApiTests.cs             end-to-end tests of the music endpoints (+ shared ApiFactory)
    ├── FavouriteTests.cs       favourites against a real Postgres
    ├── FakeUpstream.cs         canned Deezer, iTunes and Wikipedia responses
    └── TestAuthHandler.cs      fake login for /cache tests
```

**Suggested reading order:** `Program.cs` → `Endpoints.cs` → `MusicService.cs` →
`Cache.cs` → `Sources/DeezerClient.cs` → `QbeatDb.cs` → `FavouriteEndpoints.cs` →
`tests/Qbeat.Tests/ApiTests.cs`.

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
| EF Core migration | Core Data model version + migration |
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
| `ConnectionStrings:Qbeat` | Set in `appsettings.Development.json` only | Postgres for user data. **Must be set in production** (env var). |
| `Cache:PurgeIntervalMinutes` | `60` | How often expired entries are deleted |
| `RateLimit:PerMinute` | `60` | Requests per minute per client IP |

Any value can be overridden with an environment variable, using `__` for `:`:

```bash
UserAgent="QbeatAPI/1.0 (me@mail.com)" dotnet run --project src/Qbeat.Api
ConnectionStrings__Cache="Data Source=/tmp/q.db" dotnet run --project src/Qbeat.Api
ConnectionStrings__Qbeat="Host=myhost;Database=qbeat;Username=u;Password=p" dotnet run --project src/Qbeat.Api
```

`appsettings.Development.json` turns on debug logging and points at the local Docker Postgres.
Keep real passwords out of the repo: use environment variables or `dotnet user-secrets`.

### Admin JWT (for `/cache`)

```bash
dotnet user-jwts create --project src/Qbeat.Api      # prints a token
curl -H "Authorization: Bearer <token>" localhost:5090/cache/stats
curl -X DELETE -H "Authorization: Bearer <token>" localhost:5090/cache
```

`user-jwts` is for local development only. Production needs a real identity provider.

---

## Testing

**Docker must be running**: the tests start their own Postgres container.

```bash
dotnet test                                    # all tests
dotnet test --filter Album_art                 # tests whose name contains "Album_art"
dotnet test --filter FavouriteTests            # one test class
```

- `ApiFactory` (in `ApiTests.cs`) starts the full app in memory with `WebApplicationFactory`
  and calls it over HTTP.
- **Testcontainers** starts a throwaway `postgres:18` container for the test run, and the app
  runs its real migrations against it. The container is removed afterwards. The first run
  downloads the image, so it's slower.
- `FakeUpstream` replaces every outgoing HTTP call with canned JSON, so tests never call
  Deezer, iTunes or Wikipedia. Each run uses its own temporary SQLite cache file.
- `TestAuthHandler` treats a request as logged in when it has an `X-Test-User` header.
- Favourite tests use a new random device ID per test, so they don't affect each other
  while sharing one database.

**Adding a test:** add canned responses to `FakeUpstream.Respond` if needed, then add a `[Fact]`
to `ApiTests` that calls the endpoint with `_client` (anonymous) or `_admin` (logged in).
For favourites, use `NewDevice()` in `FavouriteTests`.

**Manual testing:** use `curl`, the endpoints in Rider or VS Code, or open
`http://localhost:5090/openapi/v1.json` in a tool such as Bruno or Postman.

---

## Docker

The `Dockerfile` builds a release image containing .NET 10, so the host only needs Docker.

`compose.yaml` defines two services:

| Service | What | Port |
|---|---|---|
| `db` | Postgres 18 (data in the `pgdata` volume) | 5432 |
| `api` | QbeatAPI built from the `Dockerfile` (cache in the `cache` volume) | 8080 |

```bash
docker compose up -d db          # only Postgres, for `dotnet run` development
docker compose up --build        # both → http://localhost:8080/search?q=daft+punk
docker compose logs -f api       # follow API logs
docker compose down              # stop (volumes, i.e. data, are kept)
docker compose down -v           # stop and delete all data
```

- **Multi-stage build:** compiles with the SDK image, then ships only the smaller runtime image.
- Runs as a non-root user and listens on port **8080**.
- `api` waits until Postgres is healthy, then applies migrations on start.
- Set `UserAgent` in `compose.yaml`. The Postgres password there is for local use only.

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

enum FavouriteKind: String, Codable { case artist, album, track }

struct FavouriteItem: Codable {
    let kind: FavouriteKind
    let id: Int
    let addedAt: Date      // ISO 8601: use JSONDecoder.dateDecodingStrategy = .iso8601
}
```

Device ID for favourites, created once per install:

```swift
let deviceId = UserDefaults.standard.string(forKey: "deviceId") ?? {
    let id = UUID().uuidString
    UserDefaults.standard.set(id, forKey: "deviceId")
    return id
}()
request.setValue(deviceId, forHTTPHeaderField: "X-Device-Id")
```

The `.iso8601` strategy may reject fractional seconds, so you might need a custom formatter.

Typical flow for a local library:
1. `GET /lookup?artist=…&album=…` using the file's tags, then store the returned IDs.
2. `GET /albums/{id}/art` to get the cover URL, and load it with `AsyncImage` or your image cache.
3. `GET /artists/{id}` for the artist screen.
4. `PUT /me/favourites/album/{id}` when the user taps ♥, and `GET /me/favourites` to show them.

---

## Common tasks

| Task | Where |
|---|---|
| Add a field to a response | `Models.cs`, plus the mapping in `Sources/DeezerClient.cs` |
| Add an endpoint | `Endpoints.cs`, plus a method in `MusicService.cs` and a test |
| Add a data source | New `Sources/XClient.cs`, register it with `AddHttpClient<XClient>()` in `Program.cs`, use it in `MusicService.cs` |
| Change cache lifetimes | `Day` / `Week` in `MusicService.cs` |
| Change the rate limit | `RateLimit:PerMinute` in `appsettings.json` |
| Store new user data | Entity and `DbSet` in `QbeatDb.cs`, then `dotnet ef migrations add ...` (see [Migrations](#migrations)) |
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
| Startup fails with `Failed to connect to 127.0.0.1:5432` | Postgres isn't running: `docker compose up -d db` |
| Tests fail with `Docker API responded…` or "Docker is not running" | Start Docker Desktop (and sign in if your organisation requires it) |
| `dotnet ef: command not found` | Run `dotnet tool restore` |
| `400` on `/me/favourites` | Missing `X-Device-Id` header, or `kind` isn't `artist`, `album` or `track` |
| Restore fails with `NU1903` (vulnerable package) | Pin a fixed version in `Directory.Packages.props`. Warnings are treated as errors. |

---

## Known limitations

- **Failed optional lookups are cached.** If Wikipedia or iTunes is down, `bio` or art is
  `null` for up to 7 days (clear the cache to retry).
- **Bios** come only from English Wikipedia, matched by artist name, so they can be missing or rarely wrong.
- **`/lookup`** relies on Deezer search, which is fuzzy. Check results with messy tags.
- **Rate limiting by IP** sees only the proxy's IP when deployed behind one. Add forwarded-headers middleware then.
- **SQLite cache** suits a single instance. Several instances would need a shared cache (Postgres or Redis).
- **Migrations run on startup.** That's fine for one instance; with several, run them as a separate deploy step.
- **Device IDs aren't secret or verified.** Anyone who knows an ID can read and change that
  device's favourites. Acceptable for a start; Sign in with Apple fixes it.
- **Favourites are per install.** Reinstalling the app or switching phones loses them.
- **No paging or per-device cap on favourites.** `GET /me/favourites` returns the whole list;
  only the per-IP rate limit slows a client adding rows.
- Deezer IDs are Deezer-specific. Add MusicBrainz enrichment later if you need canonical IDs.
