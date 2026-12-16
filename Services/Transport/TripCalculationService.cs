using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Fleet;

namespace ProMapCargo.Api.Services.Transport;

/// <summary>The route from /api/routing/route and the figures typed on "Kalkulacija ture".</summary>
public sealed record TripCalculationRequest
{
    /// <summary>The route line as [lon, lat] pairs (GeoJSON order).</summary>
    public IReadOnlyList<double[]> Coordinates { get; init; } = [];
    public double DistanceMeters { get; init; }
    public double DurationSeconds { get; init; }
    public Guid? VehicleId { get; init; }
    public Guid? OrderId { get; init; }
    public double? ConsumptionLPer100Km { get; init; }
    public decimal? FuelPricePerLiter { get; init; }
    public decimal? DriverCostPerDay { get; init; }
    public double? OtherWorkHours { get; init; }
    public decimal? OtherCosts { get; init; }
    public decimal? Price { get; init; }
    public decimal? TargetMarginPercent { get; init; }
    public double? EmptyReturnKm { get; init; }
    /// <summary>When the truck leaves; the arrival is the departure plus the whole trip time.</summary>
    public DateTimeOffset? DepartureAt { get; init; }
    /// <summary>Toll rates typed on the page (EUR/km per country); the rest from the settings.</summary>
    public IReadOnlyDictionary<string, decimal>? TollPerKm { get; init; }
}

public sealed record TripCalculationResponse(
    TripCalculation Calculation,
    IReadOnlyDictionary<string, double> CountryKm,
    IReadOnlyDictionary<string, decimal> TollPerKm,
    double ConsumptionLPer100Km,
    string ConsumptionSource,
    IReadOnlyList<CurrencyAmount> ReportedCosts)
{
    public IReadOnlyList<CurrencyAmount> PendingCosts { get; init; } = [];
    public Guid? PendingCostId { get; init; }

    /// <summary>The driver's share of the order's price (EUR orders only), the real cost of the trip.</summary>
    public decimal? DriverEarning { get; init; }
    public decimal? DriverEarningPercent { get; init; }
    public decimal? OrderPrice { get; init; }
    public DateTimeOffset? DepartureAt { get; init; }
    public DateTimeOffset? ArrivalAt { get; init; }
}

/// <summary>
/// Trip calculation (W6): the km per country of the route, the vehicle's own consumption from
/// iTrack when it has 50 km or more in 30 days, the toll rates of TripCalculation:TollEurPerKm.
/// </summary>
public sealed class TripCalculationService(ProMapCargoDbContext context, ICurrentUserContext currentUser, AuditWriter auditWriter, IConfiguration configuration)
    : CompanyScopedService(context, currentUser, auditWriter)
{
    // EUR per km of road in the country for a 40 t Euro VI truck: motorway rates, an estimate;
    // the settings (TripCalculation:TollEurPerKm:XX) and the page can change them.
    public static readonly IReadOnlyDictionary<string, decimal> DefaultTolls = new Dictionary<string, decimal>
    {
        ["RS"] = 0.15m, ["HR"] = 0.20m, ["SI"] = 0.30m, ["HU"] = 0.30m, ["AT"] = 0.45m, ["DE"] = 0.35m,
        ["CZ"] = 0.25m, ["SK"] = 0.22m, ["PL"] = 0.12m, ["IT"] = 0.20m, ["FR"] = 0.25m, ["BG"] = 0.17m,
        ["RO"] = 0.03m, ["MK"] = 0.08m, ["BA"] = 0.12m, ["ME"] = 0.05m, ["AL"] = 0.05m, ["GR"] = 0.15m,
        ["CH"] = 1.00m, ["BE"] = 0.20m, ["NL"] = 0.16m,
    };

    public IReadOnlyDictionary<string, decimal> Tolls()
    {
        var tolls = new Dictionary<string, decimal>(DefaultTolls);
        foreach (var child in configuration.GetSection("TripCalculation:TollEurPerKm").GetChildren())
        {
            if (decimal.TryParse(child.Value, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var rate) && rate >= 0)
            {
                tolls[child.Key.ToUpperInvariant()] = rate;
            }
        }

        return tolls;
    }

    public async Task<TripCalculationResponse> CalculateAsync(TripCalculationRequest request, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("orders.manage", "dispatch.manage", "finance.manage");

        if (request.DistanceMeters <= 0 || request.DurationSeconds <= 0 || request.Coordinates.Count < 2)
            throw new ArgumentException("Prvo izračunajte rutu.");
        if (request.Coordinates.Count > 200_000)
            throw new ArgumentException("Ruta ima previše tačaka.");
        if (request.FuelPricePerLiter is < 0 or > 10 || request.DriverCostPerDay is < 0 || request.OtherCosts is < 0 || request.Price is < 0)
            throw new ArgumentException("Cene i troškovi ne mogu biti negativni.");
        if (request.ConsumptionLPer100Km is < 5 or > 100)
            throw new ArgumentException("Potrošnja mora biti između 5 i 100 L/100 km.");

        var points = request.Coordinates.Where(c => c.Length >= 2).Select(c => (Lat: c[1], Lon: c[0])).ToList();
        var distanceKm = request.DistanceMeters / 1000;
        var countryKm = TripCalculator.CountryKm(points, distanceKm);

        var order = request.OrderId is Guid orderId
            ? await db.TransportOrders.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == orderId, ct)
              ?? throw new ValidationException("Transportni nalog nije pronađen.")
            : null;

        // The calculation is in EUR: an order in another currency has no price here, and its
        // driver's share cannot be added to EUR costs without an exchange rate.
        var inEur = order is not null && string.Equals(order.Currency, "EUR", StringComparison.OrdinalIgnoreCase);
        var earning = inEur ? TripFinance.DriverEarning(order!) : null;
        var earningPercent = inEur ? order!.DriverEarningPercent : null;
        var orderPrice = inEur ? order!.TransportPrice : null;

        var (consumption, source) = await ConsumptionAsync(companyId, request, ct);
        var (reportedCosts, pendingCosts, pendingCostId) = await ReportedCostsAsync(companyId, order, ct);
        var tolls = new Dictionary<string, decimal>(Tolls());

        // The company's own rates (/settings/tolls) for the chosen vehicle's axles and emission
        // class beat the settings; rates typed on the page beat both.
        var vehicle = request.VehicleId is Guid vid
            ? await db.Vehicles.AsNoTracking().Where(x => x.CompanyId == companyId && x.Id == vid)
                .Select(x => new { x.Axles, x.EmissionClass }).SingleOrDefaultAsync(ct)
            : null;
        var companyRates = await db.TollRates.AsNoTracking().Where(x => x.CompanyId == companyId).ToListAsync(ct);
        foreach (var (code, rate) in TollRates.ForVehicle(companyRates, vehicle?.Axles, vehicle?.EmissionClass))
        {
            tolls[code] = rate;
        }

        foreach (var (code, rate) in request.TollPerKm ?? new Dictionary<string, decimal>())
        {
            if (rate >= 0) tolls[code.ToUpperInvariant()] = rate;
        }

        var calculation = TripCalculator.Calculate(new TripCalculationInput
        {
            DistanceKm = distanceKm,
            DrivingHours = request.DurationSeconds / 3600,
            CountryKm = countryKm,
            ConsumptionLPer100Km = consumption,
            FuelPricePerLiter = request.FuelPricePerLiter ?? configuration.GetValue("TripCalculation:FuelPricePerLiter", 1.45m),
            TollPerKm = tolls,
            // With a share in the order, the day rate is only an extra per-diem, so it starts at
            // zero; without a share it stays the estimate for the driver's cost.
            DriverCostPerDay = request.DriverCostPerDay
                ?? (earning is > 0 ? 0m : configuration.GetValue("TripCalculation:DriverCostPerDay", 80m)),
            DriverEarning = earning,
            DriverEarningPercent = earningPercent,
            OtherWorkHours = request.OtherWorkHours ?? 3,
            OtherCosts = request.OtherCosts ?? 0,
            // Recorded expenses are returned separately; adding them to the full estimate
            // would count fuel, tolls and other expenses twice.
            Price = request.Price,
            TargetMarginPercent = request.TargetMarginPercent ?? 15,
            EmptyReturnKm = request.EmptyReturnKm ?? 0,
        });

        var departure = request.DepartureAt;
        var arrival = departure is { } leavesAt ? leavesAt.AddHours(calculation.TotalHours) : (DateTimeOffset?)null;

        return new TripCalculationResponse(calculation, countryKm, countryKm.Keys.ToDictionary(k => k, k => tolls.GetValueOrDefault(k)), consumption, source, reportedCosts)
        {
            PendingCosts = pendingCosts,
            PendingCostId = pendingCostId,
            DriverEarning = earning,
            DriverEarningPercent = earningPercent,
            OrderPrice = orderPrice,
            DepartureAt = departure,
            ArrivalAt = arrival,
        };
    }

    private async Task<(IReadOnlyList<CurrencyAmount> Totals, IReadOnlyList<CurrencyAmount> Pending, Guid? PendingId)> ReportedCostsAsync(Guid companyId, TransportOrder? order, CancellationToken ct)
    {
        if (order is null) return ([], [], null);

        var orderId = order.Id;
        var tripIds = await db.Trips.AsNoTracking().Where(x => x.CompanyId == companyId && x.TransportOrderId == orderId)
            .Select(x => x.Id).ToListAsync(ct);
        var costs = await db.TransportCosts.AsNoTracking()
            .Where(x => x.CompanyId == companyId &&
                        (x.TripId != null ? tripIds.Contains(x.TripId.Value) : x.TransportOrderId == orderId) &&
                        x.Status != TransportCostStatus.Rejected &&
                        x.Category != TransportCostCategory.Allowance && x.Category != TransportCostCategory.Payment)
            .Select(x => new { x.Id, x.Status, x.Currency, x.Amount })
            .ToListAsync(ct);

        var totals = costs.GroupBy(x => string.IsNullOrWhiteSpace(x.Currency) ? "EUR" : x.Currency.Trim().ToUpperInvariant())
            .OrderBy(x => x.Key == "EUR" ? 0 : 1).ThenBy(x => x.Key, StringComparer.Ordinal)
            .Select(group => new CurrencyAmount(group.Key, group.Sum(x => x.Amount))).ToList();
        var pending = costs.Where(x => x.Status == TransportCostStatus.Pending).ToList();
        var pendingTotals = pending.GroupBy(x => string.IsNullOrWhiteSpace(x.Currency) ? "EUR" : x.Currency.Trim().ToUpperInvariant())
            .OrderBy(x => x.Key == "EUR" ? 0 : 1).ThenBy(x => x.Key, StringComparer.Ordinal)
            .Select(group => new CurrencyAmount(group.Key, group.Sum(x => x.Amount))).ToList();
        return (totals, pendingTotals, pending.FirstOrDefault()?.Id);
    }

    private async Task<(double Consumption, string Source)> ConsumptionAsync(Guid companyId, TripCalculationRequest request, CancellationToken ct)
    {
        if (request.ConsumptionLPer100Km is { } typed)
        {
            return (typed, "uneto");
        }

        if (request.VehicleId is Guid vehicleId)
        {
            var since = DateTimeOffset.UtcNow.AddDays(-30);
            var samples = await db.VehicleFuelSamples.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.VehicleId == vehicleId && x.At >= since)
                .OrderBy(x => x.At)
                .Select(x => new FuelPoint(x.At, x.FuelLiters, x.OdometerKm, x.SpeedKmh))
                .ToListAsync(ct);
            if (FuelAnalysis.Analyze(samples).LitersPer100Km is { } measured)
            {
                return ((double)measured, "iTrack, poslednjih 30 dana");
            }
        }

        return (configuration.GetValue("TripCalculation:ConsumptionLPer100Km", 32d), "podrazumevano");
    }
}
