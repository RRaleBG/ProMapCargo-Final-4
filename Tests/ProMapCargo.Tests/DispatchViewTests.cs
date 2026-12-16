using ProMapCargo.Api.Pages.Dispatch;
using ProMapCargo.OfflineRouting;

namespace ProMapCargo.Tests;

public class DispatchViewTests
{
    [Theory]
    [InlineData(41.6, "42%")]
    [InlineData(122, "100%")]
    [InlineData(-3, "0%")]
    public void Progress_width_is_css_and_stays_inside_the_bar(double value, string expected) =>
        Assert.Equal(expected, DispatchView.Percent(value));

    [Fact]
    public void Clocks_show_each_limit_of_the_regulation_and_no_negative_rest()
    {
        var clocks = DispatchView.Clocks(new DrivingStatus(
            TimeSpan.FromHours(4), TimeSpan.FromMinutes(45), TimeSpan.FromHours(9.5), TimeSpan.FromHours(9), 1,
            TimeSpan.FromHours(30), TimeSpan.FromHours(60), null, [])).ToList();

        Assert.Equal([4.5, 9, 56, 90], clocks.Select(c => c.Limit.TotalHours));
        Assert.Equal("sledeća pauza 45 min", clocks[0].Note);
        Assert.Equal("preostalo 0 min", clocks[1].Note);
    }
}
