using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Transport;

// IOrderService: Transport orders with their stops; every order keeps its trip in step.
public sealed class OrderService(ProMapCargoDbContext context, ICurrentUserContext currentUser, AuditWriter auditWriter)
    : CompanyScopedService(context, currentUser, auditWriter), IOrderService
{
    // The advance is money in EUR or RSD (never in the order's currency): the two columns are
    // filled from the explicit fields, and the legacy single amount only on an EUR/RSD order.
    private static (decimal? Eur, decimal? Rsd) AdvanceAmounts(CreateTransportOrderRequest request)
        => OrderAdvances.Resolve(
            request.Currency,
            request.AdvanceAmount,
            request.AdvanceAmountEur,
            request.AdvanceAmountRsd);

    public Task<List<TransportOrder>> OrdersAsync(CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("orders.manage", "dispatch.manage");

        return db.TransportOrders
            .Where(x => x.CompanyId == companyId)
            .OrderByDescending(x => x.CreatedAt)
            .Take(500)
            .ToListAsync(ct);
    }

    public async Task<TransportOrder> CreateOrderAsync(CreateTransportOrderRequest request, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("orders.manage", "dispatch.manage");

        ValidateCreateOrderRequest(request);

        var orderNumber = request.OrderNumber.Trim();

        var exists = await db.TransportOrders
            .AnyAsync(
                x => x.CompanyId == companyId &&
                     x.OrderNumber == orderNumber,
                ct);

        if (exists)
        {
            throw new InvalidOperationException(
                $"Transportni nalog sa brojem '{orderNumber}' već postoji.");
        }

        var now = DateTimeOffset.UtcNow;
        var driver = await FindOrderDriverAsync(companyId, request.DriverId, ct);
        var (advanceEur, advanceRsd) = AdvanceAmounts(request);

        await using var transaction =
            await db.Database.BeginTransactionAsync(ct);

        var order = new TransportOrder
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,

            OrderNumber = orderNumber,
            CustomerName = request.CustomerName.Trim(),
            CustomerId = (await Customers.CustomerService.ForOrderAsync(db, companyId, request.CustomerName, request.Currency, ct)).Id,

            Status = driver is null ? TransportOrderStatus.Draft : TransportOrderStatus.Assigned,
            Priority = request.Priority,

            CargoDescription = Clean(request.CargoDescription),
            CargoWeightTons = request.CargoWeightTons,
            CargoVolumeM3 = request.CargoVolumeM3,
            Pallets = request.Pallets,
            Hazmat = request.Hazmat,

            DriverId = driver?.Id,
            VehicleId = driver?.CurrentVehicleId,
            TransportPrice = request.TransportPrice,
            DriverEarningPercent = request.DriverEarningPercent,
            AdvanceAmountEur = advanceEur,
            AdvanceAmountRsd = advanceRsd,
            Currency = NormalizeCurrency(request.Currency),

            CreatedAt = now,
            UpdatedAt = now
        };

        db.TransportOrders.Add(order);

        var stops = request.Stops.Select((requestStop, index) => new TransportStop {
            Id = Guid.NewGuid(),

            CompanyId = companyId,
            TransportOrderId = order.Id,

            Sequence = index + 1,

            Type = requestStop.Type,
            Status = TransportStopStatus.Planned,

            Name = requestStop.Name.Trim(),

            Address = Clean(requestStop.Address),
            City = Clean(requestStop.City),

            CountryCode = NormalizeCountryCode(requestStop.CountryCode),

            Latitude = requestStop.Latitude,
            Longitude = requestStop.Longitude,

            PlannedAt = requestStop.PlannedAt,

            WaitingMinutes = 0,
            ServiceMinutes = requestStop.ServiceMinutes,

            Notes = Clean(requestStop.Notes)
        
        }).ToList();

        db.TransportStops.AddRange(stops);

        // Every order is carried out as a trip: it is created with the order and follows it.
        var trip = new Trip
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            TransportOrderId = order.Id,
            TripNumber = order.OrderNumber,
            CreatedAt = now,
        };
        ApplyOrderToTrip(order, stops, trip);
        db.Trips.Add(trip);

        audit.Add("Order.Create", nameof(TransportOrder), order.Id, new { order.OrderNumber, order.CustomerName, Stops = stops.Count, order.DriverId, TripId = trip.Id });

        await db.SaveChangesAsync(ct);

        await transaction.CommitAsync(ct);

        return order;
    }

    private async Task<Driver?> FindOrderDriverAsync(Guid companyId, Guid? driverId, CancellationToken ct)
    {
        if (driverId is not Guid id)
        {
            return null;
        }

        return await db.Drivers.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == id, ct)
               ?? throw new ArgumentException("Izabrani vozač ne postoji.");
    }

    /// <summary>
    /// Copies what the trip takes from its order: driver, vehicle, currency and the planned
    /// times of the first and last stop. A finished or cancelled trip is left as it was.
    /// </summary>
    private static void ApplyOrderToTrip(TransportOrder order, IReadOnlyList<TransportStop> stops, Trip trip)
    {
        if (trip.Status is TripStatus.Completed or TripStatus.Cancelled)
        {
            return;
        }

        trip.DriverId = order.DriverId;
        trip.VehicleId = order.VehicleId;
        trip.Currency = order.Currency;
        trip.TripNumber ??= order.OrderNumber;

        var ordered = stops.OrderBy(x => x.Sequence).ToList();
        trip.PlannedStartAt = ordered.FirstOrDefault()?.PlannedAt;
        trip.PlannedArrivalAt = ordered.LastOrDefault()?.PlannedAt;

        if (trip.Status == TripStatus.Planned)
        {
            trip.ExecutionState = order.DriverId is null ? TripExecutionState.Planned : TripExecutionState.Assigned;
        }
    }

    public async Task<TransportOrder?> OrderAsync(Guid orderId, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("orders.manage", "dispatch.manage");

        return await db.TransportOrders
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.CompanyId == companyId &&
                     x.Id == orderId,
                ct);
    }

    private static void ValidateCreateOrderRequest(CreateTransportOrderRequest request)
    {
        if (request is null)
        {
            throw new ArgumentException("Podaci transportnog naloga nisu poslati.");
        }

        if (string.IsNullOrWhiteSpace(request.OrderNumber))
        {
            throw new ArgumentException("Broj naloga je obavezan.");
        }

        if (request.OrderNumber.Trim().Length > 100)
        {
            throw new ArgumentException("Broj naloga može imati najviše 100 karaktera.");
        }

        if (string.IsNullOrWhiteSpace(request.CustomerName))
        {
            throw new ArgumentException("Klijent je obavezan.");
        }

        if (request.CustomerName.Trim().Length > 200)
        {
            throw new ArgumentException("Naziv klijenta može imati najviše 200 karaktera.");
        }

        if (request.CargoWeightTons is < 0)
        {
            throw new ArgumentException("Težina tereta ne može biti negativna.");
        }

        if (request.CargoVolumeM3 is < 0)
        {
            throw new ArgumentException("Zapremina tereta ne može biti negativna.");
        }

        if (request.Pallets is < 0)
        {
            throw new ArgumentException("Broj paleta ne može biti negativan.");
        }

        if (request.TransportPrice is < 0)
        {
            throw new ArgumentException("Cena transporta ne može biti negativna.");
        }

        if (request.DriverEarningPercent is < 0 or > 100)
        {
            throw new ArgumentException("Zarada vozača mora biti između 0 i 100 %.");
        }

        if (request.AdvanceAmount is < 0 || request.AdvanceAmountEur is < 0 || request.AdvanceAmountRsd is < 0)
        {
            throw new ArgumentException("Akontacija ne može biti negativna.");
        }

        // The old single amount meant "in the order's currency"; an advance is only EUR or RSD,
        // so for any other order currency it is refused instead of being relabelled.
        if (request.AdvanceAmount is not null && !OrderAdvances.InOrderCurrency(request.Currency))
        {
            throw new ArgumentException(OrderAdvances.CurrencyRule);
        }

        if (!string.IsNullOrWhiteSpace(request.Currency) && request.Currency.Trim().Length != 3)
        {
            throw new ArgumentException("Valuta mora imati 3 slova (npr. EUR, RSD).");
        }

        if (request.Stops is null || request.Stops.Count < 2)
        {
            throw new ArgumentException("Nalog mora imati najmanje dve transportne tačke.");
        }

        var hasLoading = request.Stops.Any(
            x => x.Type is
                TransportStopType.Loading or
                TransportStopType.LoadingAndUnloading);

        if (!hasLoading)
        {
            throw new ArgumentException("Nalog mora imati najmanje jednu utovarnu tačku.");
        }

        var hasUnloading = request.Stops.Any(
            x => x.Type is
                TransportStopType.Unloading or
                TransportStopType.LoadingAndUnloading);

        if (!hasUnloading)
        {
            throw new ArgumentException("Nalog mora imati najmanje jednu istovarnu tačku.");
        }

        for (var i = 0; i < request.Stops.Count; i++)
        {
            var stop = request.Stops[i];

            var stopNumber = i + 1;

            if (string.IsNullOrWhiteSpace(stop.Name))
            {
                throw new ArgumentException($"Transportna tačka {stopNumber}: naziv je obavezan.");
            }

            if (stop.Name.Trim().Length > 200)
            {
                throw new ArgumentException($"Transportna tačka {stopNumber}: naziv može imati najviše 200 karaktera.");
            }

            if (stop.Latitude is < -90 or > 90)
            {
                throw new ArgumentException($"Transportna tačka {stopNumber}: neispravna geografska širina.");
            }

            if (stop.Longitude is < -180 or > 180)
            {
                throw new ArgumentException($"Transportna tačka {stopNumber}: neispravna geografska dužina.");
            }

            // 0 / 0 means "not filled in": the driver's navigation would have no start or destination.
            if (stop.Latitude == 0 && stop.Longitude == 0)
            {
                throw new ArgumentException($"Transportna tačka {stopNumber} ({stop.Name?.Trim()}): lokacija nije izabrana. Izaberite je iz pretrage.");
            }

            if (stop.ServiceMinutes is < 0 or > 1440)
            {
                throw new ArgumentException($"Transportna tačka {stopNumber}: " + "vreme servisa mora biti između 0 i 1440 minuta.");
            }

            if (!string.IsNullOrWhiteSpace(stop.CountryCode) &&  stop.CountryCode.Trim().Length != 2)
            {
                throw new ArgumentException( $"Transportna tačka {stopNumber}: " + "CountryCode mora imati 2 karaktera.");
            }
        }
    }

    public async Task<List<OrderOverview>> OrdersOverviewAsync(CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("orders.manage", "dispatch.manage");

        var orders = await db.TransportOrders.AsNoTracking()
            .Where(x => x.CompanyId == companyId)
            .OrderByDescending(x => x.CreatedAt)
            .Take(500)
            .ToListAsync(ct);
        var ids = orders.Select(x => x.Id).ToList();
        var stops = await db.TransportStops.AsNoTracking()
            .Where(x => x.CompanyId == companyId && ids.Contains(x.TransportOrderId))
            .OrderBy(x => x.Sequence)
            .ToListAsync(ct);
        var drivers = await db.Drivers.AsNoTracking().Where(x => x.CompanyId == companyId).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        var vehicles = await db.Vehicles.AsNoTracking().Where(x => x.CompanyId == companyId).ToDictionaryAsync(x => x.Id, x => x.Registration, ct);
        var trips = await db.Trips.AsNoTracking()
            .Where(x => x.CompanyId == companyId && ids.Contains(x.TransportOrderId))
            .ToListAsync(ct);
        var costs = await db.TransportCosts.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.TransportOrderId != null && ids.Contains(x.TransportOrderId.Value) && x.Status != TransportCostStatus.Rejected)
            .GroupBy(x => new { Order = x.TransportOrderId!.Value, x.Currency })
            .Select(g => new { g.Key.Order, g.Key.Currency, Amount = g.Sum(x => x.Amount) })
            .ToListAsync(ct);

        return orders.Select(order =>
        {
            var trip = trips.Where(t => t.TransportOrderId == order.Id).OrderByDescending(t => t.CreatedAt).FirstOrDefault();
            return new OrderOverview(
                order,
                stops.Where(x => x.TransportOrderId == order.Id).ToList(),
                order.DriverId is { } d && drivers.TryGetValue(d, out var driverName) ? driverName : null,
                order.VehicleId is { } v && vehicles.TryGetValue(v, out var registration) ? registration : null,
                trip?.Id,
                trip?.TripNumber,
                trip?.RouteProgressPercent,
                costs.Where(x => x.Order == order.Id && string.Equals(x.Currency, order.Currency, StringComparison.OrdinalIgnoreCase)).Sum(x => x.Amount),
                costs.Where(x => x.Order == order.Id)
                    .GroupBy(x => (x.Currency ?? "EUR").ToUpperInvariant())
                    .OrderBy(g => g.Key == "EUR" ? 0 : 1).ThenBy(g => g.Key)
                    .Select(g => new CurrencyTotal(g.Key, g.Sum(x => x.Amount)))
                    .ToList());
        }).ToList();
    }

    public async Task<OrderBoard> OrderBoardAsync(CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("orders.manage", "dispatch.manage");

        // The same orders as the overview: the newest 500.
        var orders = await db.TransportOrders.AsNoTracking()
            .Where(x => x.CompanyId == companyId)
            .OrderByDescending(x => x.CreatedAt)
            .Take(500)
            .ToListAsync(ct);
        var ids = orders.Select(x => x.Id).ToList();
        var stops = await db.TransportStops.AsNoTracking()
            .Where(x => x.CompanyId == companyId && ids.Contains(x.TransportOrderId))
            .ToListAsync(ct);
        var trips = await db.Trips.AsNoTracking()
            .Where(x => x.CompanyId == companyId && ids.Contains(x.TransportOrderId))
            .ToListAsync(ct);
        var tripIds = trips.Select(x => x.Id).ToList();
        var costs = await db.TransportCosts.AsNoTracking()
            .Where(x => x.CompanyId == companyId &&
                        ((x.TransportOrderId != null && ids.Contains(x.TransportOrderId.Value)) || (x.TripId != null && tripIds.Contains(x.TripId.Value))))
            .ToListAsync(ct);
        var invoices = await (from line in db.InvoiceLines.AsNoTracking()
                              join invoice in db.Invoices.AsNoTracking() on line.InvoiceId equals invoice.Id
                              where line.CompanyId == companyId && invoice.CompanyId == companyId
                                    && line.TransportOrderId != null && ids.Contains(line.TransportOrderId.Value)
                                    && invoice.Status != InvoiceStatus.Cancelled
                              select new { OrderId = line.TransportOrderId!.Value, invoice.Id, invoice.Number, invoice.Status, invoice.CreatedAt })
            .ToListAsync(ct);
        var invoiceLinks = invoices.GroupBy(x => x.OrderId).ToDictionary(
            group => group.Key,
            group =>
            {
                var invoice = group.OrderByDescending(x => x.CreatedAt).First();
                return new OrderInvoiceLink(invoice.Id, invoice.Number, invoice.Status);
            });
        var drivers = await db.Drivers.AsNoTracking().Where(x => x.CompanyId == companyId).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        var vehicles = await db.Vehicles.AsNoTracking().Where(x => x.CompanyId == companyId).ToDictionaryAsync(x => x.Id, x => x.Registration, ct);

        return OrderBoardBuilder.Build(new OrderBoardData(orders, stops, trips, costs, drivers, vehicles, invoiceLinks), DateTimeOffset.UtcNow);
    }

    public async Task<OrderDetails?> OrderDetailsAsync(Guid orderId, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("orders.manage", "dispatch.manage");
        var order = await db.TransportOrders.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == orderId, ct);
        if (order is null)
        {
            return null;
        }

        var stops = await db.TransportStops.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.TransportOrderId == orderId)
            .OrderBy(x => x.Sequence)
            .ToListAsync(ct);
        return new OrderDetails(order, stops);
    }

    public async Task<TransportOrder> UpdateOrderAsync(Guid orderId, CreateTransportOrderRequest request, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("orders.manage", "dispatch.manage");
        ValidateCreateOrderRequest(request);

        var order = await db.TransportOrders.SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == orderId, ct)
                    ?? throw new KeyNotFoundException("Transportni nalog nije pronađen.");

        var orderNumber = request.OrderNumber.Trim();
        if (await db.TransportOrders.AnyAsync(x => x.CompanyId == companyId && x.Id != orderId && x.OrderNumber == orderNumber, ct))
        {
            throw new InvalidOperationException($"Transportni nalog sa brojem '{orderNumber}' već postoji.");
        }

        var driver = await FindOrderDriverAsync(companyId, request.DriverId, ct);

        var newCurrency = NormalizeCurrency(request.Currency);
        if (!string.Equals(newCurrency, order.Currency, StringComparison.OrdinalIgnoreCase))
        {
            // There are no exchange rates: changing the currency of an order that already holds
            // money would keep the numbers and change their meaning (1.000 EUR -> 1.000 RSD).
            var currentTrip = await db.Trips
                .Where(x => x.CompanyId == companyId && x.TransportOrderId == order.Id)
                .OrderByDescending(x => x.CreatedAt)
                .FirstOrDefaultAsync(ct);

            var hasCosts = await db.TransportCosts
                .AnyAsync(x => x.CompanyId == companyId && x.TransportOrderId == order.Id, ct);
            var hasInvoice = await db.InvoiceLines
                .AnyAsync(x => x.CompanyId == companyId && x.TransportOrderId == order.Id, ct);

            if (!OrderCurrencyChange.CanChange(order, currentTrip, hasCosts, hasInvoice))
            {
                throw new ArgumentException(OrderCurrencyChange.Message);
            }
        }

        var old = new { order.OrderNumber, order.CustomerName, order.Priority, order.CargoWeightTons, order.DriverId, order.TransportPrice, order.DriverEarningPercent, order.AdvanceAmountEur, order.AdvanceAmountRsd };
        order.OrderNumber = orderNumber;
        order.CustomerName = request.CustomerName.Trim();
        order.CustomerId = (await Customers.CustomerService.ForOrderAsync(db, companyId, request.CustomerName, request.Currency, ct)).Id;
        order.Priority = request.Priority;
        order.CargoDescription = Clean(request.CargoDescription);
        order.CargoWeightTons = request.CargoWeightTons;
        order.CargoVolumeM3 = request.CargoVolumeM3;
        order.Pallets = request.Pallets;
        order.Hazmat = request.Hazmat;
        if (order.DriverId != driver?.Id)
        {
            // A new driver brings his current vehicle; the same driver keeps the order's vehicle.
            order.VehicleId = driver?.CurrentVehicleId;
        }
        order.DriverId = driver?.Id;
        if (driver is not null && order.Status == TransportOrderStatus.Draft)
        {
            order.Status = TransportOrderStatus.Assigned;
        }
        order.TransportPrice = request.TransportPrice;
        order.DriverEarningPercent = request.DriverEarningPercent;
        var (advanceEur, advanceRsd) = AdvanceAmounts(request);
        order.AdvanceAmountEur = advanceEur;
        order.AdvanceAmountRsd = advanceRsd;
        order.Currency = newCurrency;
        order.UpdatedAt = DateTimeOffset.UtcNow;

        // Stops are replaced by the edited list; progress already recorded on a stop that
        // keeps its place in the sequence is kept.
        var existing = await db.TransportStops.Where(x => x.CompanyId == companyId && x.TransportOrderId == orderId).ToListAsync(ct);
        db.TransportStops.RemoveRange(existing);
        var newStops = request.Stops.Select((requestStop, index) =>
        {
            var previous = existing.FirstOrDefault(x => x.Sequence == index + 1);
            return new TransportStop
            {
                Id = Guid.NewGuid(),
                CompanyId = companyId,
                TransportOrderId = order.Id,
                Sequence = index + 1,
                Type = requestStop.Type,
                Status = previous?.Status ?? TransportStopStatus.Planned,
                Name = requestStop.Name.Trim(),
                Address = Clean(requestStop.Address),
                City = Clean(requestStop.City),
                CountryCode = NormalizeCountryCode(requestStop.CountryCode),
                Latitude = requestStop.Latitude,
                Longitude = requestStop.Longitude,
                PlannedAt = requestStop.PlannedAt,
                ArrivedAt = previous?.ArrivedAt,
                CompletedAt = previous?.CompletedAt,
                WaitingMinutes = previous?.WaitingMinutes ?? 0,
                ServiceMinutes = requestStop.ServiceMinutes,
                Notes = Clean(requestStop.Notes),
            };
        }).ToList();
        db.TransportStops.AddRange(newStops);

        var trip = await db.Trips
            .Where(x => x.CompanyId == companyId && x.TransportOrderId == order.Id)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(ct);
        if (trip is null)
        {
            // Orders saved before trips were created with the order get theirs now.
            trip = new Trip { Id = Guid.NewGuid(), CompanyId = companyId, TransportOrderId = order.Id, CreatedAt = DateTimeOffset.UtcNow };
            db.Trips.Add(trip);
        }
        else if (trip.TripNumber == old.OrderNumber)
        {
            trip.TripNumber = order.OrderNumber;
        }
        ApplyOrderToTrip(order, newStops, trip);

        audit.Add("Order.Update", nameof(TransportOrder), order.Id, new { order.OrderNumber, order.CustomerName, order.Priority, order.CargoWeightTons, order.DriverId, order.TransportPrice, order.DriverEarningPercent, order.AdvanceAmountEur, order.AdvanceAmountRsd }, old);
        await db.SaveChangesAsync(ct);
        return order;
    }

    // ---- Vehicles ("Novo vozilo") ----
}
