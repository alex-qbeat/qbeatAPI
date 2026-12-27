using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Qbeat.Api;
using Qbeat.Api.Sources;

var builder = WebApplication.CreateBuilder(args);
var services = builder.Services;
var userAgent = builder.Configuration["UserAgent"]!; // Wikipedia asks for a contact in the UA

services.AddDbContext<CacheDb>(o => o.UseSqlite(builder.Configuration.GetConnectionString("Cache")));
services.AddDbContext<QbeatDb>(o => o.UseNpgsql(builder.Configuration.GetConnectionString("Qbeat")));
services.AddSingleton(TimeProvider.System);
services.AddScoped<Cache>();
services.AddScoped<MusicService>();
services.AddHostedService<CachePurger>();

services.ConfigureHttpClientDefaults(b => b.ConfigureHttpClient(c =>
{
    c.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
    c.Timeout = TimeSpan.FromSeconds(10);
}));
services.AddHttpClient<DeezerClient>(c => c.BaseAddress = new Uri("https://api.deezer.com/"));
services.AddHttpClient<ITunesClient>();
services.AddHttpClient<WikipediaClient>();

// Reads are public; only /cache needs a JWT (settings in "Authentication:Schemes:Bearer").
services.AddAuthentication().AddJwtBearer();
services.AddAuthorization();

services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
        RateLimitPartition.GetFixedWindowLimiter(
            ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = builder.Configuration.GetValue("RateLimit:PerMinute", 60),
                Window = TimeSpan.FromMinutes(1),
            }));
});

services.AddHealthChecks().AddDbContextCheck<CacheDb>().AddDbContextCheck<QbeatDb>();
services.AddOpenApi();
services.AddProblemDetails();
// Enums as "album" rather than 1.
services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

using (var scope = app.Services.CreateScope())
{
    // No migrations for the cache: it is disposable, so a schema change just means deleting qbeat.db.
    await scope.ServiceProvider.GetRequiredService<CacheDb>().Database.EnsureCreatedAsync();
    // Fine for a single instance; with several, run migrations as a separate deploy step.
    await scope.ServiceProvider.GetRequiredService<QbeatDb>().Database.MigrateAsync();
}

app.MapGet("/", () => "Qbeat API is running. Try GET /search?q=daft+punk");
app.MapHealthChecks("/health");
app.MapQbeat();
app.MapFavourites();

await app.RunAsync();

public partial class Program;
