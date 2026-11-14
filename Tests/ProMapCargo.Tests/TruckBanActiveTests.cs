using ProMapCargo.Api.Controllers;
using ProMapCargo.Api.Services.TruckBans;

namespace ProMapCargo.Tests;

public sealed class TruckBanActiveTests
{
    private static TruckBan Ban(DateTime date, int start, int end) =>
        new(1, "AT", "Austria", date, start, end, false, "", "approved", DateTime.UtcNow, null, null, null);

    [Theory]
    // Austria, Saturday 31 Oct 2026 15:00-24:00 local (CET, UTC+1)
    [InlineData("2026-10-31T13:59:00Z", false)]
    [InlineData("2026-10-31T14:00:00Z", true)]
    [InlineData("2026-10-31T22:59:00Z", true)]
    [InlineData("2026-10-31T23:00:00Z", false)] // midnight local: the Sunday row takes over
    public void Ban_is_evaluated_in_the_country_time_zone(string utc, bool expected)
    {
        var ban = Ban(new DateTime(2026, 10, 31), 15 * 60, 24 * 60);
        Assert.Equal(expected, TruckBansController.IsActive(ban, "Europe/Vienna", DateTimeOffset.Parse(utc)));
    }
}
