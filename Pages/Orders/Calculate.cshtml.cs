using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Infrastructure.Web;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services;
using ProMapCargo.Api.Services.Finance;
using ProMapCargo.Api.Services.Transport;

namespace ProMapCargo.Api.Pages.Orders;

/// <summary>
/// /orders/calculate (?order= to start from an order): is the order worth taking (W6). The page
/// script asks /api/routing/route for the truck route and api/business/trip-calculation for the
/// costs (TripCalculator); the vehicles, the order's places and price come with the page.
///
/// Everything the order already knows (driver's share, planned dates, recorded costs) comes with
/// the page too, so the calculation is checked against the real order instead of a blank estimate.
/// </summary>
public sealed class CalculateModel(ProMapCargoDbContext db, ICurrentUserContext current, TripCalculationService calculations, IConfiguration configuration) : PageModel
{
    public sealed record VehicleChoice(Guid Id, string Label, decimal Weight, decimal Height, decimal Width, decimal Length, decimal AxleLoad, int Axles);

    public sealed record Place(string Label, double Lat, double Lon);

    /// <summary>One recorded expense, as the trip details show it.</summary>
    public sealed record CostLine(string Category, string Amount, string Payment, string Status, string StatusCss, DateTimeOffset At, string? Notes, Guid? ReceiptFileId);

    public IReadOnlyList<VehicleChoice> Vehicles { get; private set; } = [];

    public Place? From { get; private set; }

    public Place? To { get; private set; }

    public decimal? Price { get; private set; }

    public string? OrderNumber { get; private set; }

    public Guid? OrderId { get; private set; }

    public string? TripNumber { get; private set; }

    /// <summary>The driver's share of the price from the order (16 %), the real cost of the trip.</summary>
    public decimal? DriverEarningPercent { get; private set; }

    public decimal? DriverEarning { get; private set; }

    /// <summary>Planned loading and unloading, from the trip or the stops; null when not entered.</summary>
    public DateTimeOffset? PlannedDeparture { get; private set; }

    public DateTimeOffset? PlannedArrival { get; private set; }

    public IReadOnlyList<CostLine> Costs { get; private set; } = [];

    public decimal FuelPrice => configuration.GetValue("TripCalculation:FuelPricePerLiter", 1.45m);

    /// <summary>Without a share in the order the day rate is the estimate; with a share it starts at zero.</summary>
    public decimal DriverCostPerDay => DriverEarning is > 0 ? 0m : configuration.GetValue("TripCalculation:DriverCostPerDay", 80m);

    /// <summary>Value for the datetime-local field (Belgrade time), empty when nothing is planned.</summary>
    public string DepartureValue => PlannedDeparture is { } departure
        ? DisplayFormat.Local(departure).ToString("yyyy-MM-ddTHH:mm", System.Globalization.CultureInfo.InvariantCulture)
        : "";

    public IReadOnlyDictionary<string, decimal> Tolls => calculations.Tolls();

    public async Task OnGetAsync(Guid? order, CancellationToken ct)
    {
        if (current.CompanyId is not Guid companyId) return;

        Vehicles = (await db.Vehicles.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.Type != VehicleType.Trailer && x.Status != VehicleStatus.Inactive)
                .OrderBy(x => x.Registration)
                .ToListAsync(ct))
            .Select(x => new VehicleChoice(x.Id, string.IsNullOrWhiteSpace(x.Name) || x.Name == x.Registration ? x.Registration : $"{x.Registration} · {x.Name}",
                x.GrossWeightTons, x.HeightMeters, x.WidthMeters, x.LengthMeters, x.AxleLoadTons, x.Axles))
            .ToList();

        if (order is not Guid orderId ||
            await db.TransportOrders.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == orderId, ct) is not { } found)
        {
            return;
        }

        OrderId = found.Id;
        OrderNumber = found.OrderNumber;
        var inEur = string.Equals(found.Currency, "EUR", StringComparison.OrdinalIgnoreCase);
        Price = inEur ? found.TransportPrice : null;
        DriverEarningPercent = inEur ? found.DriverEarningPercent : null;
        DriverEarning = inEur ? TripFinance.DriverEarning(found) : null;

        var stops = await db.TransportStops.AsNoTracking().Where(x => x.TransportOrderId == orderId).OrderBy(x => x.Sequence).ToListAsync(ct);
        var from = stops.FirstOrDefault(x => x.Type is TransportStopType.Loading or TransportStopType.LoadingAndUnloading) ?? stops.FirstOrDefault();
        var to = stops.LastOrDefault(x => x.Type is TransportStopType.Unloading or TransportStopType.LoadingAndUnloading) ?? stops.LastOrDefault();
        From = from is null ? null : new Place(from.City ?? from.Name, from.Latitude, from.Longitude);
        To = to is null || to == from ? null : new Place(to.City ?? to.Name, to.Latitude, to.Longitude);

        var trip = await db.Trips.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.TransportOrderId == orderId)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(ct);
        TripNumber = trip?.TripNumber;
        PlannedDeparture = trip?.PlannedStartAt ?? stops.FirstOrDefault()?.PlannedAt;
        PlannedArrival = trip?.PlannedArrivalAt ?? stops.LastOrDefault()?.PlannedAt;

        // The same rows the trip details show, so the calculation can be compared with them.
        var costs = await db.TransportCosts.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.TransportOrderId == orderId)
            .OrderBy(x => x.IncurredAt ?? x.CreatedAt)
            .ToListAsync(ct);

        Costs = costs.Select(cost =>
        {
            var (statusLabel, statusCss) = CostLabels.Status(cost.Status.ToString());
            return new CostLine(
                CostLabels.Category(cost.Category.ToString()),
                DisplayFormat.Number(cost.Amount, 2, cost.Currency),
                CostLabels.Payment(cost.PaymentMethod),
                statusLabel,
                statusCss,
                cost.IncurredAt ?? cost.CreatedAt,
                cost.Notes,
                cost.ReceiptFileId);
        }).ToList();
    }
}
