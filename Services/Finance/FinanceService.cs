using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Finance;

/// <summary>Costs on /finance and the phone: a new cost with its receipt, dispatch approves or rejects it (reads: FinanceQueries).</summary>
public interface IFinanceService
{
    Task<object> AddCostAsync(CostForm form, CancellationToken ct);

    /// <summary>Corrects a recorded cost; every edit goes back to "on review".</summary>
    Task<object> UpdateCostAsync(Guid id, CostForm form, CancellationToken ct);

    Task<object> SetStatusAsync(Guid id, CostStatusRequest request, CancellationToken ct);
}

public sealed class FinanceService(ProMapCargoDbContext db, ICurrentUserContext current, AuditWriter audit, FileStorageService files) : IFinanceService
{
    public async Task<object> AddCostAsync(CostForm form, CancellationToken ct)
    {
        var c = current.CompanyId ?? throw new UnauthorizedAccessException();

        if (!Enum.TryParse<TransportCostCategory>(form.Category, true, out var category))
            throw new ValidationException("Kategorija troška nije ispravna.");
        if (form.Amount is not > 0)
            throw new ValidationException("Iznos mora biti veći od nule.");

        // A driver account records its own costs; dispatch records them for the trip's driver.
        var ownDriverId = await db.Drivers.Where(x => x.CompanyId == c && x.UserId == current.UserId).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
        var trip = form.TripId is { } tripId ? await db.Trips.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == c && x.Id == tripId, ct) : null;
        if (form.TripId is not null && trip is null)
            throw new ValidationException("Izabrana tura ne postoji.");
        if (form.VehicleId is { } vehicleId && !await db.Vehicles.AnyAsync(x => x.CompanyId == c && x.Id == vehicleId, ct))
            throw new ValidationException("Izabrano vozilo ne postoji.");

        var canManage = FinanceAccess.IsStaff(current);
        if (FinanceAccess.AssignedOnly(current) && (trip?.DriverId is not { } assigned
            || !await db.Drivers.AnyAsync(x => x.CompanyId == c && x.Id == assigned && x.DispatcherUserId == current.UserId, ct)))
            throw new PermissionDeniedException();
        if (!canManage && (ownDriverId is null || (trip is not null && trip.DriverId != ownDriverId)))
        {
            // A driver records costs only on his own trips.
            throw new PermissionDeniedException("Trošak možete uneti samo na svoju turu.");
        }

        var driverId = trip?.DriverId ?? ownDriverId;

        // Sent again by the phone (the first answer was lost): the stored expense, no copy.
        if (form.ClientId is { } clientId &&
            await db.TransportCosts.AsNoTracking().Where(x => x.CompanyId == c && x.ClientId == clientId).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct) is { } existingId)
        {
            return new { Id = existingId };
        }

        StoredFile? receipt;
        try
        {
            receipt = await files.SaveAsync(form.Receipt, c, ct);
        }
        catch (ArgumentException ex)
        {
            throw new ValidationException(ex.Message);
        }

        var quantity = form.Quantity is > 0 ? form.Quantity.Value : 1;
        var cost = new TransportCost
        {
            Id = Guid.NewGuid(),
            CompanyId = c,
            TransportOrderId = trip?.TransportOrderId,
            TripId = trip?.Id,
            Category = category,
            Source = TransportCostSource.Manual,
            ReferenceType = trip is null ? null : nameof(Trip),
            ReferenceId = trip?.Id,
            Quantity = quantity,
            Unit = category == TransportCostCategory.Fuel ? "l" : "kom",
            UnitPrice = form.UnitPrice is > 0 ? form.UnitPrice.Value : form.Amount.Value / quantity,
            Amount = form.Amount.Value,
            // The phone sends the currency of the country (RSD, HUF, ...); older clients send none.
            Currency = NormalizeCurrency(form.Currency),
            IsEstimated = false,
            CreatedAt = DateTimeOffset.UtcNow,
            Notes = Clean(form.Notes),
            Status = TransportCostStatus.Pending,
            IncurredAt = (form.IncurredAt ?? DateTimeOffset.UtcNow).ToUniversalTime(),
            Location = Clean(form.Location),
            CountryCode = Clean(form.CountryCode)?.ToUpperInvariant(),
            PaymentMethod = Clean(form.PaymentMethod),
            CardLabel = form.PaymentMethod is "cash" ? null : Clean(form.CardLabel),
            OdometerKm = form.OdometerKm,
            VehicleId = form.VehicleId ?? trip?.VehicleId ?? (ownDriverId is { } currentDriverId
                ? await db.Drivers.Where(x => x.CompanyId == c && x.Id == currentDriverId).Select(x => x.CurrentVehicleId).FirstOrDefaultAsync(ct)
                : null),
            DriverId = driverId,
            ReceiptFileId = receipt?.Id,
            CreatedByUserId = current.UserId,
            ClientId = form.ClientId,
        };
        db.TransportCosts.Add(cost);

        if (cost.VehicleId is { } costVehicle && form.OdometerKm is { } km)
        {
            var vehicle = await db.Vehicles.SingleAsync(x => x.Id == costVehicle, ct);
            if (vehicle.OdometerKm is null || km > vehicle.OdometerKm) vehicle.OdometerKm = km;
        }

        audit.Add("Cost.Create", nameof(TransportCost), cost.Id, new { Category = cost.Category.ToString(), cost.Amount, cost.Currency, cost.Location });
        await db.SaveChangesAsync(ct);
        return new { cost.Id };
    }

    public async Task<object> UpdateCostAsync(Guid id, CostForm form, CancellationToken ct)
    {
        var c = current.CompanyId ?? throw new UnauthorizedAccessException();

        if (!Enum.TryParse<TransportCostCategory>(form.Category, true, out var category))
            throw new ValidationException("Kategorija troška nije ispravna.");
        if (form.Amount is not > 0)
            throw new ValidationException("Iznos mora biti veći od nule.");

        var cost = await FinanceAccess.Costs(db, current).SingleOrDefaultAsync(x => x.Id == id, ct)
                   ?? throw new NotFoundException("NotFound", "Trošak nije pronađen.");

        var ownDriverId = await db.Drivers.Where(x => x.CompanyId == c && x.UserId == current.UserId).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
        var staff = FinanceAccess.IsStaff(current);
        var owner = ownDriverId is not null && cost.DriverId == ownDriverId;
        if (!staff && !owner)
        {
            throw new PermissionDeniedException("Trošak možete izmeniti samo svoj.");
        }

        // A driver corrects only what dispatch has not approved yet; an approved cost is a
        // matter for dispatch. Every change goes back to the review queue.
        if (!staff && cost.Status is not (TransportCostStatus.Pending or TransportCostStatus.Rejected))
        {
            throw new ValidationException("Odobren trošak ne možete menjati; javite dispečingu.");
        }

        var old = new { Category = cost.Category.ToString(), cost.Amount, cost.Currency, cost.PaymentMethod, Status = cost.Status.ToString() };
        cost.Category = category;
        cost.Amount = form.Amount.Value;
        cost.Currency = NormalizeCurrency(form.Currency);
        cost.PaymentMethod = Clean(form.PaymentMethod);
        cost.CardLabel = cost.PaymentMethod is "cash" ? null : Clean(form.CardLabel);
        cost.Notes = Clean(form.Notes);
        cost.Location = Clean(form.Location);
        if (form.IncurredAt is { } at) cost.IncurredAt = at.ToUniversalTime();
        if (form.Quantity is > 0) cost.Quantity = form.Quantity.Value;
        if (form.UnitPrice is > 0) cost.UnitPrice = form.UnitPrice.Value;
        if (form.OdometerKm is { } km) cost.OdometerKm = km;
        if (form.Receipt is not null)
        {
            try
            {
                if (await files.SaveAsync(form.Receipt, c, ct) is { } receipt)
                {
                    cost.ReceiptFileId = receipt.Id;
                }
            }
            catch (ArgumentException ex)
            {
                throw new ValidationException(ex.Message);
            }
        }

        cost.Status = TransportCostStatus.Pending;
        audit.Add("Cost.Update", nameof(TransportCost), cost.Id,
            new { Category = cost.Category.ToString(), cost.Amount, cost.Currency, cost.PaymentMethod, cost.Notes, Status = cost.Status.ToString() },
            old);
        await db.SaveChangesAsync(ct);
        return new { cost.Id, Status = cost.Status.ToString() };
    }

    public async Task<object> SetStatusAsync(Guid id, CostStatusRequest request, CancellationToken ct)
    {
        if (!FinanceAccess.CanReview(current)) throw new PermissionDeniedException();
        var c = current.CompanyId ?? throw new UnauthorizedAccessException();
        if (!Enum.TryParse<TransportCostStatus>(request.Status, true, out var status))
            throw new ValidationException("Status nije ispravan.");

        var cost = await FinanceAccess.Costs(db, current).SingleOrDefaultAsync(x => x.Id == id, ct);
        if (cost is null) throw new NotFoundException("NotFound", "Nije pronađeno.");
        var old = cost.Status.ToString();
        cost.Status = status;
        audit.Add("Cost.Status", nameof(TransportCost), cost.Id, new { Status = status.ToString() }, new { Status = old });
        await db.SaveChangesAsync(ct);
        return new { cost.Id, Status = status.ToString() };
    }

    private static string NormalizeCurrency(string? value)
    {
        var code = value?.Trim().ToUpperInvariant();
        return code is { Length: 3 } && code.All(char.IsAsciiLetterUpper) ? code : "EUR";
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class CostForm
{
    /// <summary>Set when an existing cost is corrected instead of a new one recorded.</summary>
    public Guid? Id { get; set; }
    public string? Category { get; set; }
    public Guid? TripId { get; set; }
    public decimal? Amount { get; set; }
    public DateTimeOffset? IncurredAt { get; set; }
    public string? Location { get; set; }
    public string? CountryCode { get; set; }
    public string? PaymentMethod { get; set; }
    public string? CardLabel { get; set; }
    public decimal? Quantity { get; set; }
    public decimal? UnitPrice { get; set; }
    public int? OdometerKm { get; set; }
    public Guid? VehicleId { get; set; }
    public string? Notes { get; set; }
    /// <summary>ISO 4217 code (EUR, RSD, HUF, ...); EUR when missing or not three letters.</summary>
    public string? Currency { get; set; }
    public IFormFile? Receipt { get; set; }
    /// <summary>The phone's own id of the expense (safe to send again); optional.</summary>
    public Guid? ClientId { get; set; }
}

public sealed record CostStatusRequest(string Status);
