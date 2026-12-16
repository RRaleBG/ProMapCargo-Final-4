using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Fleet;

namespace ProMapCargo.Tests;

/// <summary>CO2e of a trip (ISO 14083 way, EN 16258 factors): fuel source, WTW/TTW, intensity.</summary>
public class EmissionsTests
{
    [Fact]
    public void Measured_fuel_wins_and_diesel_factors_apply()
    {
        // 1000 km, 300 l measured, 20 t of cargo.
        var e = Emissions.ForTrip(FuelType.Diesel, 1_000_000, 300m, 28m, 20m);

        Assert.Equal(FuelBasis.Measured, e.Basis);
        Assert.Equal(300m, e.FuelLiters);
        Assert.Equal(972m, e.WellToWheelKg);   // 300 x 3.24
        Assert.Equal(801m, e.TankToWheelKg);   // 300 x 2.67
        Assert.Equal(20_000m, e.TonneKm);
        Assert.Equal(48.6m, e.GramsPerTonneKm); // 972 kg / 20 000 tkm
    }

    [Fact]
    public void Without_samples_the_vehicle_average_then_the_default_is_used()
    {
        var average = Emissions.ForTrip(FuelType.Diesel, 500_000, null, 32m, null);
        var fallback = Emissions.ForTrip(FuelType.Diesel, 500_000, 0m, null, null);

        Assert.Equal(FuelBasis.VehicleAverage, average.Basis);
        Assert.Equal(160m, average.FuelLiters);
        Assert.Equal(FuelBasis.Default, fallback.Basis);
        Assert.Equal(150m, fallback.FuelLiters);
        Assert.Null(fallback.TonneKm);
        Assert.Null(fallback.GramsPerTonneKm);
    }

    [Fact]
    public void Gas_and_electric_vehicles_get_no_litre_factor()
    {
        var e = Emissions.ForTrip(FuelType.LNG, 100_000, 25m, null, 10m);

        Assert.Null(e.WellToWheelKg);
        Assert.Null(e.TankToWheelKg);
        Assert.Null(e.GramsPerTonneKm);
    }
}
