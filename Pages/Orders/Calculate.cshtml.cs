using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Pages.Orders;

/// <summary>
/// /orders/calculate (?order= to start from an order): is the order worth taking (W6). The page
/// script asks /api/routing/route for the truck route and api/business/trip-calculation for the
/// costs (TripCalculator); the vehicles, the order's places and price come with the page.
/// </summary>
public sealed class CalculateModel(ProMapCargoDbContext db, ICurrentUserContext current, TripCalculationService calculations, IConfiguration configuration) : PageModel
{
    public sealed record VehicleChoice(Guid Id, string Label, decimal Weight, decimal Height, decimal Width, decimal Length, decimal AxleLoad, int Axles);

    public sealed record Place(string Label, double Lat, double Lon);

    public IReadOnlyList<VehicleChoice> Vehicles { get; private set; } = [];

    public Place? From { get; private set; }

    public Place? To { get; private set; }

    public decimal? Price { get; private set; }

    public string? OrderNumber { get; private set; }

    public Guid? OrderId { get; private set; }

    public decimal FuelPrice => configuration.GetValue("TripCalculation:FuelPricePerLiter", 1.45m);

    public decimal DriverCostPerDay => configuration.GetValue("TripCalculation:DriverCostPerDay", 80m);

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

        if (order is Guid orderId && await db.TransportOrders.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == orderId, ct) is { } found)
        {
            OrderId = found.Id;
            OrderNumber = found.OrderNumber;
            Price = found.Currency == "EUR" ? found.TransportPrice : null;
            var stops = await db.TransportStops.AsNoTracking().Where(x => x.TransportOrderId == orderId).OrderBy(x => x.Sequence).ToListAsync(ct);
            var from = stops.FirstOrDefault(x => x.Type is TransportStopType.Loading or TransportStopType.LoadingAndUnloading) ?? stops.FirstOrDefault();
            var to = stops.LastOrDefault(x => x.Type is TransportStopType.Unloading or TransportStopType.LoadingAndUnloading) ?? stops.LastOrDefault();
            From = from is null ? null : new Place(from.City ?? from.Name, from.Latitude, from.Longitude);
            To = to is null || to == from ? null : new Place(to.City ?? to.Name, to.Latitude, to.Longitude);
        }
    }
}
