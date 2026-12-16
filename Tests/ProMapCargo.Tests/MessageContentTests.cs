using ProMapCargo.OfflineRouting;
using ProMapCargo.Api.Services.Communication;

namespace ProMapCargo.Tests;

/// <summary>Poruke: the kind of a file and the links (Google Maps places) in a message text.</summary>
public class MessageContentTests
{
    [Theory]
    [InlineData("image/jpeg", "image")]
    [InlineData("video/mp4", "video")]
    [InlineData("video/quicktime", "video")]
    [InlineData("application/pdf", "pdf")]
    [InlineData("application/zip", "file")]
    [InlineData(null, "file")]
    public void Kind_of_a_file(string? contentType, string kind) => Assert.Equal(kind, MessageContent.Kind(contentType));

    [Fact]
    public void Text_and_links_in_order_without_the_full_stop_after_a_link()
    {
        var parts = MessageContent.Segments("Utovar ovde: https://example.com/a?b=1. Hvala");

        Assert.Equal(["Utovar ovde: ", "https://example.com/a?b=1", ". Hvala"], parts.Select(x => x.Text));
        Assert.Equal("https://example.com/a?b=1", parts[1].Url);
        Assert.Null(parts[1].Map);
    }

    [Fact]
    public void A_place_link_gives_the_pin_and_the_name()
    {
        var map = MessageContent.Map("https://www.google.com/maps/place/Hotel+Moskva,+Beograd/@44.8131,20.4600,17z/data=!3m1!4b1!4m6!3m5!1s0x0:0x0!8m2!3d44.81312!4d20.46075");

        Assert.NotNull(map);
        Assert.Equal((44.81312, 20.46075), (map.Latitude!.Value, map.Longitude!.Value));
        Assert.Equal("Hotel Moskva, Beograd", map.Place);
        Assert.Equal("44.81312, 20.46075", map.PointText);
    }

    [Theory]
    [InlineData("https://maps.google.com/?q=45.2551,19.8451", 45.2551, 19.8451)]
    [InlineData("https://www.google.com/maps/search/?api=1&query=43.3209%2C21.8958", 43.3209, 21.8958)]
    [InlineData("https://www.google.com/maps/dir/?api=1&destination=44.01652,21.00591", 44.01652, 21.00591)]
    [InlineData("https://www.google.com/maps/@44.8125,20.4573,15z", 44.8125, 20.4573)]
    public void Coordinates_from_the_usual_link_forms(string url, double lat, double lon)
    {
        var map = MessageContent.Map(url);

        Assert.NotNull(map);
        Assert.Equal((lat, lon), (map.Latitude!.Value, map.Longitude!.Value));
    }

    [Fact]
    public void A_short_link_from_the_phone_is_a_map_without_a_point()
    {
        var maps = MessageContent.Maps("Evo lokacije https://maps.app.goo.gl/AbCdEf12345 i https://example.com");

        var map = Assert.Single(maps);
        Assert.Equal("https://maps.app.goo.gl/AbCdEf12345", map.Url);
        Assert.False(map.HasPoint);
    }

    [Fact]
    public void Other_google_pages_are_not_maps()
    {
        Assert.Null(MessageContent.Map("https://www.google.com/search?q=maps"));
        Assert.Null(MessageContent.Map("https://goo.gl/abc"));
    }

    [Fact]
    public void The_list_says_what_was_sent()
    {
        Assert.Equal("Video", MessagePreview.Of("", "video/mp4", "snimak.mp4"));
        Assert.Equal("PDF: CMR.pdf", MessagePreview.Of(null, "application/pdf", "CMR.pdf"));
        Assert.Equal("Fotografija", MessagePreview.Of(null, "image/jpeg", "a.jpg"));
    }

    [Fact]
    public void A_long_link_is_shown_short_and_kept_whole()
    {
        var link = MessageContent.Segments("https://www.google.com/maps/place/Hotel+Moskva,+Beograd/@44.8131,20.4600,17z")[0];

        Assert.Equal("google.com/maps/place/Hotel+Moskva,+Beog…", link.Label);
        Assert.Equal("https://www.google.com/maps/place/Hotel+Moskva,+Beograd/@44.8131,20.4600,17z", link.Url);
        Assert.Equal("example.com/a", MessageContent.Segments("https://example.com/a")[0].Label);
    }
}
