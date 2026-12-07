using ProMapCargo.Api.Services.Fleet;

namespace ProMapCargo.Tests;

/// <summary>Regular service by km and date (W2).</summary>
public class MaintenancePlanTests
{
    private static readonly DateOnly Today = new(2026, 12, 7);
    private static readonly DateOnly Since = new(2025, 1, 1);

    [Fact]
    public void No_interval_is_unknown()
    {
        Assert.Equal(ServiceState.Unknown, MaintenancePlan.Next(null, null, 500_000, Today, null, null, Since).State);
    }

    [Fact]
    public void Km_are_counted_from_the_last_service()
    {
        var due = MaintenancePlan.Next(60_000, null, 1_050_655, Today, new DateOnly(2026, 6, 1), 1_000_000, Since);

        Assert.Equal(1_060_000, due.DueKm);
        Assert.Equal(9_345, due.KmLeft);
        Assert.Equal(ServiceState.Ok, due.State);
    }

    [Fact]
    public void Close_in_km_is_soon_and_past_is_overdue()
    {
        Assert.Equal(ServiceState.Soon, MaintenancePlan.Next(60_000, null, 1_058_500, Today, null, 1_000_000, Since).State);
        var late = MaintenancePlan.Next(60_000, null, 1_061_500, Today, null, 1_000_000, Since);
        Assert.Equal(ServiceState.Overdue, late.State);
        Assert.Equal("kasni 1.500 km", late.Text);
    }

    [Fact]
    public void Months_count_from_the_last_service_or_from_when_the_vehicle_was_entered()
    {
        var fromService = MaintenancePlan.Next(null, 12, null, Today, new DateOnly(2026, 1, 1), null, Since);
        Assert.Equal(new DateOnly(2027, 1, 1), fromService.DueDate);
        Assert.Equal(ServiceState.Soon, fromService.State); // 25 days

        var neverServiced = MaintenancePlan.Next(null, 12, null, Today, null, null, Since);
        Assert.Equal(ServiceState.Overdue, neverServiced.State);
    }

    [Fact]
    public void Whichever_comes_first_decides()
    {
        // Plenty of km left, but the date has passed.
        var due = MaintenancePlan.Next(100_000, 6, 1_010_000, Today, new DateOnly(2026, 5, 1), 1_000_000, Since);

        Assert.Equal(ServiceState.Overdue, due.State);
    }

    [Fact]
    public void Km_interval_without_a_service_entry_with_km_waits_for_one()
    {
        var due = MaintenancePlan.Next(60_000, null, 1_050_000, Today, null, null, Since);

        Assert.Equal(ServiceState.Unknown, due.State);
        Assert.Equal("unesite poslednji servis sa kilometražom", due.Text);
    }
}

public class SerbianCountTests
{
    [Theory]
    [InlineData(1, "1 kupac")]
    [InlineData(3, "3 kupca")]
    [InlineData(5, "5 kupaca")]
    [InlineData(11, "11 kupaca")]
    [InlineData(12, "12 kupaca")]
    [InlineData(21, "21 kupac")]
    [InlineData(22, "22 kupca")]
    public void Count_takes_the_right_word(int n, string expected)
        => Assert.Equal(expected, ProMapCargo.Api.Infrastructure.Web.DisplayFormat.Count(n, "kupac", "kupca", "kupaca"));
}
