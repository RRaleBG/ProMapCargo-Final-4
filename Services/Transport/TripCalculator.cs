using ProMapCargo.Api.Infrastructure.Web;
using ProMapCargo.OfflineRouting;

namespace ProMapCargo.Api.Services.Transport;

/// <summary>What the calculation needs besides the route (all money in EUR).</summary>
public sealed record TripCalculationInput
{
    public double DistanceKm { get; init; }
    public double DrivingHours { get; init; }
    /// <summary>Km driven in each country (ISO code) along the route.</summary>
    public IReadOnlyDictionary<string, double> CountryKm { get; init; } = new Dictionary<string, double>();
    public double ConsumptionLPer100Km { get; init; } = 32;
    public decimal FuelPricePerLiter { get; init; } = 1.45m;
    /// <summary>Toll per km in each country (EUR); a country not listed has none.</summary>
    public IReadOnlyDictionary<string, decimal> TollPerKm { get; init; } = new Dictionary<string, decimal>();
    public decimal DriverCostPerDay { get; init; } = 80m;
    /// <summary>The driver's share of the price from the order (16 % of 8.600 € = 1.376 €).</summary>
    public decimal? DriverEarning { get; init; }
    /// <summary>The percent behind <see cref="DriverEarning"/>, for the detail line.</summary>
    public decimal? DriverEarningPercent { get; init; }
    /// <summary>Loading, unloading, border: hours of work besides driving.</summary>
    public double OtherWorkHours { get; init; } = 3;
    public decimal OtherCosts { get; init; }
    public decimal ReportedCosts { get; init; }
    /// <summary>The price offered by the customer (null: only the costs and the suggested price).</summary>
    public decimal? Price { get; init; }
    /// <summary>Margin wanted on the costs, for the suggested price (percent).</summary>
    public decimal TargetMarginPercent { get; init; } = 15m;
    /// <summary>Return empty: the km back count too (a quarter of the way is a usual guess).</summary>
    public double EmptyReturnKm { get; init; }
}

public sealed record TripCostLine(string Label, decimal Amount, string? Detail = null);

public sealed record TripCalculation(
    double DistanceKm,
    double DrivingHours,
    int Days,
    double TotalHours,
    double FuelLiters,
    IReadOnlyList<TripCostLine> Lines,
    decimal TotalCost,
    decimal CostPerKm,
    decimal SuggestedPrice,
    decimal? Profit,
    decimal? MarginPercent,
    decimal? PricePerKm);

/// <summary>
/// Is an order worth taking (W6): fuel (consumption x price), tolls per country (km x rate),
/// the driver's days by EU 561 (9 h driving a day, 45 min break per 4 h 30, 11 h daily rest),
/// other costs; against the offered price: profit, margin and price per km.
/// An estimate: tolls are per km of the whole way in the country, not per motorway section.
/// </summary>
public static class TripCalculator
{
    public static TripCalculation Calculate(TripCalculationInput input)
    {
        var loadedKm = Math.Max(0, input.DistanceKm);
        var totalKm = loadedKm + Math.Max(0, input.EmptyReturnKm);
        var drivingHours = Math.Max(0, input.DrivingHours) * (loadedKm > 0 ? totalKm / loadedKm : 1);

        // Days by EU 561: 9 h of driving a day; breaks and other work on top; a daily rest between days.
        var days = Math.Max(1, (int)Math.Ceiling(drivingHours / DrivingRules.DailyDriving.TotalHours - 1e-9));
        var breaks = Math.Floor(drivingHours / DrivingRules.MaxContinuous.TotalHours) * DrivingRules.FullBreak.TotalHours;
        var totalHours = drivingHours + breaks + input.OtherWorkHours + (days - 1) * 11;

        var liters = totalKm * input.ConsumptionLPer100Km / 100;
        var lines = new List<TripCostLine>
        {
            new("Gorivo", Money((decimal)liters * input.FuelPricePerLiter),
                F($"{liters:0} L × {input.FuelPricePerLiter:0.00} € ({input.ConsumptionLPer100Km:0.#} L/100 km)")),
        };

        foreach (var (country, km) in input.CountryKm.OrderByDescending(x => x.Value))
        {
            if (input.TollPerKm.TryGetValue(country, out var rate) && rate > 0 && km > 0)
            {
                lines.Add(new($"Putarina {Countries.SerbianName(country)}", Money((decimal)km * rate), F($"{km:0} km × {rate:0.000} €")));
            }
        }

        // The driver is paid a share of the price (the order says 16 %): that is the real cost of
        // the trip. A daily rate is only an estimate used when the order has no share, or an
        // extra per-diem the company pays on top of the share.
        if (input.DriverEarning is decimal earning && earning > 0)
        {
            lines.Add(new("Zarada vozača", Money(earning),
                input.DriverEarningPercent is decimal percent && input.Price is decimal orderPrice
                    ? F($"{percent:0.#} % od {DisplayFormat.Number(orderPrice, 2, "€")}")
                    : "iz naloga"));
        }

        if (input.DriverCostPerDay > 0)
        {
            lines.Add(new(input.DriverEarning is > 0 ? "Dnevnice" : "Vozač (dnevnice)",
                Money(days * input.DriverCostPerDay),
                F($"{days} {(days == 1 ? "dan" : "dana")} × {input.DriverCostPerDay:0} €")));
        }

        if (input.OtherCosts > 0)
        {
            lines.Add(new("Ostali troškovi", Money(input.OtherCosts)));
        }
        if (input.ReportedCosts > 0)
        {
            lines.Add(new("Već prijavljeni troškovi", Money(input.ReportedCosts), "Evidentirani troškovi naloga u EUR"));
        }

        var total = lines.Sum(x => x.Amount);
        var suggested = Money(total * (1 + input.TargetMarginPercent / 100m));
        decimal? profit = input.Price is { } price ? price - total : null;
        decimal? margin = input.Price is > 0 ? Math.Round(profit!.Value / input.Price.Value * 100m, 1) : null;
        decimal? pricePerKm = input.Price is { } p && loadedKm > 0 ? Math.Round(p / (decimal)loadedKm, 2) : null;

        return new TripCalculation(
            Math.Round(totalKm, 1),
            Math.Round(drivingHours, 2),
            days,
            Math.Round(totalHours, 1),
            Math.Round(liters, 0),
            lines,
            total,
            totalKm > 0 ? Math.Round(total / (decimal)totalKm, 3) : 0,
            suggested,
            profit,
            margin,
            pricePerKm);
    }

    /// <summary>Km per country from the route line, the way RouteBans splits it (every ~2 km).</summary>
    public static Dictionary<string, double> CountryKm(IReadOnlyList<(double Lat, double Lon)> points, double distanceKm)
    {
        const double seconds = 1000; // any duration: the legs are proportional to the distance
        return RouteBans.Legs(points, seconds)
            .GroupBy(x => x.CountryCode)
            .Select(g => (Code: g.Key, Km: Math.Round(g.Sum(l => l.ToSeconds - l.FromSeconds) / seconds * distanceKm, 1)))
            .Where(x => x.Km >= 1)
            .ToDictionary(x => x.Code, x => x.Km);
    }

    private static string F(FormattableString text) => text.ToString(DisplayFormat.Culture);

    private static decimal Money(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
