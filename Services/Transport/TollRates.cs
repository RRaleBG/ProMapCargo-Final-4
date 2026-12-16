using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Transport;

/// <summary>Which of the company's toll rates applies to a vehicle. Pure, so tested.</summary>
public static class TollRates
{
    /// <summary>The axle class of a vehicle: 2, 3, 4, or 5 for five and more.</summary>
    public static int AxleClass(int axles) => Math.Clamp(axles, 2, 5);

    /// <summary>"Euro 6", "EURO VI", "euro-6" all mean the same class.</summary>
    public static string? NormalizeEmission(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var text = new string(value.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray()).Replace("EURO", "");
        var roman = text switch
        {
            "I" => "1", "II" => "2", "III" => "3", "IV" => "4", "V" => "5", "VI" => "6", "VII" => "7",
            "EEV" => "EEV",
            _ => text,
        };
        return roman.Length == 0 ? null : roman == "EEV" ? "EEV" : "EURO " + roman;
    }

    /// <summary>
    /// Rate per country for the vehicle: a rate for its axles and emission class beats one for
    /// only one of them, which beats a rate for every vehicle. Without a vehicle only rates for
    /// every vehicle count.
    /// </summary>
    public static Dictionary<string, decimal> ForVehicle(IEnumerable<TollRate> rates, int? axles, string? emissionClass)
    {
        var axleClass = axles is { } a ? AxleClass(a) : (int?)null;
        var emission = NormalizeEmission(emissionClass);

        return rates
            .Where(r => r.Axles is null || r.Axles == axleClass)
            .Where(r => r.EmissionClass is null || NormalizeEmission(r.EmissionClass) == emission)
            .GroupBy(r => r.CountryCode.Trim().ToUpperInvariant())
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(r => (r.Axles is null ? 0 : 2) + (r.EmissionClass is null ? 0 : 1)).First().EurPerKm);
    }
}
