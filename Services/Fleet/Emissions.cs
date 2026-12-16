using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Fleet;

/// <summary>Where the fuel of a trip comes from in the CO2 report.</summary>
public enum FuelBasis
{
    /// <summary>Measured: the vehicle's iTrack fuel samples over the trip.</summary>
    Measured,
    /// <summary>Estimated: km x the vehicle's own measured average consumption.</summary>
    VehicleAverage,
    /// <summary>Estimated: km x <see cref="Emissions.DefaultLitersPer100Km"/>.</summary>
    Default,
}

public sealed record TripEmission(decimal FuelLiters, FuelBasis Basis, decimal? WellToWheelKg, decimal? TankToWheelKg, decimal? TonneKm, decimal? GramsPerTonneKm);

/// <summary>
/// Greenhouse gas of a trip in the way ISO 14083 asks for road freight: fuel used x an emission
/// factor, well-to-wheel (WTW, with fuel production) and tank-to-wheel (TTW, the exhaust), and the
/// intensity per tonne-km. The factors are the EN 16258 defaults (kg CO2e per litre); ISO 14083
/// accepts such recognised defaults when the fuel supplier gives none. Only liquid fuels measured
/// in litres are counted (LNG/CNG are sold by the kg, electric by the kWh): those return null.
/// </summary>
public static class Emissions
{
    /// <summary>A loaded 40-t articulated truck, when the vehicle has no measured average yet.</summary>
    public const decimal DefaultLitersPer100Km = 30m;

    // EN 16258:2012, Annex A: kg CO2e per litre.
    private static readonly IReadOnlyDictionary<FuelType, (decimal Wtw, decimal Ttw)> Factors = new Dictionary<FuelType, (decimal, decimal)>
    {
        [FuelType.Diesel] = (3.24m, 2.67m),
        [FuelType.Petrol] = (2.88m, 2.42m),
    };

    public static (decimal Wtw, decimal Ttw)? FactorsFor(FuelType fuel)
        => Factors.TryGetValue(fuel, out var f) ? f : null;

    /// <summary>
    /// The emission of one trip. <paramref name="measuredLiters"/> from the fuel samples wins;
    /// otherwise the distance with the vehicle's average, otherwise with the default consumption.
    /// </summary>
    public static TripEmission ForTrip(FuelType fuel, double distanceMeters, decimal? measuredLiters, decimal? vehicleLitersPer100Km, decimal? cargoTons)
    {
        var km = (decimal)Math.Max(0, distanceMeters) / 1000m;
        var (liters, basis) = measuredLiters is > 0
            ? (measuredLiters.Value, FuelBasis.Measured)
            : vehicleLitersPer100Km is > 0
                ? (km * vehicleLitersPer100Km.Value / 100m, FuelBasis.VehicleAverage)
                : (km * DefaultLitersPer100Km / 100m, FuelBasis.Default);
        liters = Math.Round(liters, 1);

        var factors = FactorsFor(fuel);
        decimal? wtw = factors is { } f ? Math.Round(liters * f.Wtw, 1) : null;
        decimal? ttw = factors is { } g ? Math.Round(liters * g.Ttw, 1) : null;
        decimal? tonneKm = cargoTons is > 0 && km > 0 ? Math.Round(cargoTons.Value * km, 1) : null;
        decimal? intensity = wtw is { } w && tonneKm is > 0 ? Math.Round(w * 1000m / tonneKm.Value, 1) : null;
        return new TripEmission(liters, basis, wtw, ttw, tonneKm, intensity);
    }

    public static string BasisLabel(FuelBasis basis) => basis switch
    {
        FuelBasis.Measured => "izmereno (iTrack)",
        FuelBasis.VehicleAverage => "procena (prosek vozila)",
        _ => $"procena ({DefaultLitersPer100Km:0} l/100 km)",
    };
}
