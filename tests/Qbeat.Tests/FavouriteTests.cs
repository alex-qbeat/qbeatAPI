using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Qbeat.Api;

namespace Qbeat.Tests;

public sealed class FavouriteTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    // A fresh device per test keeps tests independent while sharing one database.
    private HttpClient NewDevice()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(FavouriteEndpoints.DeviceHeader, Guid.NewGuid().ToString());
        return client;
    }

    private static Task<List<FavouriteItem>?> ListAsync(HttpClient client, string query = "") =>
        client.GetFromJsonAsync<List<FavouriteItem>>($"/me/favourites{query}", Json);

    [Fact]
    public async Task Add_list_remove()
    {
        var device = NewDevice();

        var added = await device.PutAsync(new Uri("/me/favourites/album/302127", UriKind.Relative), null);
        Assert.Equal(HttpStatusCode.NoContent, added.StatusCode);
        Assert.Equal(
            [FavouriteKind.Album],
            (await ListAsync(device))!.Select(f => f.Kind));

        var removed = await device.DeleteAsync(new Uri("/me/favourites/album/302127", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Empty((await ListAsync(device))!);
    }

    [Fact]
    public async Task Adding_twice_keeps_one()
    {
        var device = NewDevice();

        await device.PutAsync(new Uri("/me/favourites/track/1", UriKind.Relative), null);
        await device.PutAsync(new Uri("/me/favourites/track/1", UriKind.Relative), null);

        Assert.Single((await ListAsync(device))!);
    }

    [Fact]
    public async Task List_filters_by_kind_newest_first()
    {
        var device = NewDevice();
        await device.PutAsync(new Uri("/me/favourites/artist/27", UriKind.Relative), null);
        await device.PutAsync(new Uri("/me/favourites/album/1", UriKind.Relative), null);
        await device.PutAsync(new Uri("/me/favourites/album/2", UriKind.Relative), null);

        var albums = await ListAsync(device, "?kind=album");

        Assert.Equal([2L, 1L], albums!.Select(f => f.Id));
    }

    [Fact]
    public async Task Devices_do_not_see_each_others_favourites()
    {
        await NewDevice().PutAsync(new Uri("/me/favourites/artist/27", UriKind.Relative), null);

        Assert.Empty((await ListAsync(NewDevice()))!);
    }

    [Fact]
    public async Task Missing_device_id_is_400()
    {
        var response = await factory.CreateClient().GetAsync(new Uri("/me/favourites", UriKind.Relative));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("playlist")]
    [InlineData("7")]
    [InlineData("1")]
    public async Task Unknown_kind_is_400(string kind)
    {
        var device = NewDevice();
        var uri = new Uri($"/me/favourites/{kind}/1", UriKind.Relative);

        Assert.Equal(HttpStatusCode.BadRequest, (await device.PutAsync(uri, null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await device.DeleteAsync(uri)).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await device.GetAsync(new Uri($"/me/favourites?kind={kind}", UriKind.Relative))).StatusCode);
    }

    [Fact]
    public async Task Kind_is_case_insensitive()
    {
        var device = NewDevice();

        await device.PutAsync(new Uri("/me/favourites/Album/1", UriKind.Relative), null);

        Assert.Single((await ListAsync(device, "?kind=ALBUM"))!);
    }
}
