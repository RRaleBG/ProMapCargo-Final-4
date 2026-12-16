using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Infrastructure.Web;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Transport;

namespace ProMapCargo.Api.Services.Invoicing;

/// <summary>What "Nova faktura" sends: the customer, its orders and the VAT.</summary>
public sealed record InvoiceRequest
{
    public Guid CustomerId { get; init; }
    public IReadOnlyList<Guid> OrderIds { get; init; } = [];
    public DateOnly? IssueDate { get; init; }
    public DateOnly? ServiceDate { get; init; }
    public decimal VatRate { get; init; }
    public string? VatExemptionNote { get; init; }
    public string? Note { get; init; }
}

/// <summary>An order ready to invoice: delivered (or linked to a completed trip), priced and not yet invoiced.</summary>
public sealed record InvoiceableOrder(Guid Id, string OrderNumber, string Route, decimal Price, string Currency, DateTimeOffset DoneAt);

public sealed record InvoiceRow(Invoice Invoice, bool Overdue, int DaysLate);

/// <summary>Receivables of one customer in one currency: open and overdue.</summary>
public sealed record Receivable(Guid CustomerId, string CustomerName, string Currency, decimal Open, decimal Overdue, int Invoices);

public sealed record InvoiceBoard(IReadOnlyList<InvoiceRow> Rows, IReadOnlyList<Receivable> Receivables, IReadOnlyList<CurrencyTotal> OpenTotals, IReadOnlyList<CurrencyTotal> OverdueTotals);

public sealed record InvoiceDocument(Invoice Invoice, IReadOnlyList<InvoiceLine> Lines, Company Issuer, bool Overdue);

/// <summary>
/// Invoices from transport orders (W4): an order delivered with an agreed price is invoiced
/// once (a cancelled invoice frees it again). Number per company and year, due date from the
/// customer's payment days, status issued / paid / cancelled, overdue when open after the due date.
/// </summary>
public sealed class InvoiceService(ProMapCargoDbContext context, ICurrentUserContext currentUser, AuditWriter auditWriter)
    : CompanyScopedService(context, currentUser, auditWriter)
{
    private static readonly TransportOrderStatus[] Done = [TransportOrderStatus.Delivered, TransportOrderStatus.Closed];

    private void RequireFinance() => Require("finance.manage", "orders.manage");

    private static DateOnly Today => DateOnly.FromDateTime(DisplayFormat.Local(DateTimeOffset.UtcNow).DateTime);

    public async Task<InvoiceBoard> BoardAsync(string? status, Guid? customerId, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        RequireFinance();
        var today = Today;

        var all = await db.Invoices.AsNoTracking()
            .Where(x => x.CompanyId == companyId && (customerId == null || x.CustomerId == customerId))
            .OrderByDescending(x => x.Year).ThenByDescending(x => x.Sequence)
            .Take(1000)
            .ToListAsync(ct);

        var rows = all.Select(x => new InvoiceRow(x, InvoiceMath.Overdue(x.Status, x.DueDate, today), Math.Max(0, today.DayNumber - x.DueDate.DayNumber)))
            .Where(r => status switch
            {
                "open" => r.Invoice.Status == InvoiceStatus.Issued,
                "overdue" => r.Overdue,
                "paid" => r.Invoice.Status == InvoiceStatus.Paid,
                "cancelled" => r.Invoice.Status == InvoiceStatus.Cancelled,
                _ => true,
            })
            .ToList();

        var open = all.Where(x => x.Status == InvoiceStatus.Issued).ToList();
        var receivables = open.GroupBy(x => (x.CustomerId, x.Currency))
            .Select(g => new Receivable(g.Key.CustomerId, g.First().CustomerName, g.Key.Currency,
                g.Sum(x => x.TotalAmount),
                g.Where(x => x.DueDate < today).Sum(x => x.TotalAmount),
                g.Count()))
            .OrderByDescending(x => x.Overdue).ThenByDescending(x => x.Open)
            .ToList();

        return new InvoiceBoard(
            rows,
            receivables,
            open.GroupBy(x => x.Currency).Select(g => new CurrencyTotal(g.Key, g.Sum(x => x.TotalAmount))).ToList(),
            open.Where(x => x.DueDate < today).GroupBy(x => x.Currency).Select(g => new CurrencyTotal(g.Key, g.Sum(x => x.TotalAmount))).ToList());
    }

    /// <summary>The customer's delivered orders (including legacy completed trips) with a price that are not on an invoice yet.</summary>
    public async Task<IReadOnlyList<InvoiceableOrder>> InvoiceableOrdersAsync(Guid customerId, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        RequireFinance();

        var invoiced = InvoicedOrderIds(companyId);
        var completedTripOrderIds = db.Trips.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.Status == TripStatus.Completed)
            .Select(x => x.TransportOrderId);
        var orders = await db.TransportOrders.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.CustomerId == customerId && x.Status != TransportOrderStatus.Draft
                        && x.Status != TransportOrderStatus.Cancelled
                        && (Done.Contains(x.Status) || completedTripOrderIds.Contains(x.Id))
                        && x.TransportPrice > 0 && !invoiced.Contains(x.Id))
            .OrderBy(x => x.UpdatedAt)
            .ToListAsync(ct);
        var orderIds = orders.Select(x => x.Id).ToList();
        var completedAtByOrder = await db.Trips.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.Status == TripStatus.Completed && orderIds.Contains(x.TransportOrderId))
            .GroupBy(x => x.TransportOrderId)
            .Select(group => new { OrderId = group.Key, CompletedAt = group.Max(x => x.CompletedAt) })
            .ToDictionaryAsync(x => x.OrderId, x => x.CompletedAt, ct);
        var routes = await RoutesAsync(companyId, orderIds, ct);
        return orders.Select(x => new InvoiceableOrder(x.Id, x.OrderNumber, routes.GetValueOrDefault(x.Id, ""), x.TransportPrice!.Value, x.Currency,
            completedAtByOrder.GetValueOrDefault(x.Id) ?? x.UpdatedAt)).ToList();
    }

    public async Task<Invoice> CreateAsync(InvoiceRequest request, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        RequireFinance();

        if (request.OrderIds.Count == 0) throw new ValidationException("Izaberite bar jedan nalog za fakturu.");
        if (!InvoiceMath.VatRates.Contains(request.VatRate)) throw new ValidationException("Stopa PDV-a može biti 20 %, 10 % ili 0 %.");

        var customer = await db.Customers.SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == request.CustomerId, ct)
                       ?? throw new NotFoundException("NotFound", "Klijent nije pronađen.");
        var available = (await InvoiceableOrdersAsync(customer.Id, ct)).ToDictionary(x => x.Id);
        var chosen = request.OrderIds.Distinct().Select(id => available.GetValueOrDefault(id)).ToList();
        if (chosen.Any(x => x is null))
        {
            throw new ConflictException("Conflict", "Neki od izabranih naloga je već fakturisan, nije isporučen ili nije ovog klijenta. Osvežite stranu.");
        }

        var orders = chosen.Select(x => x!).ToList();
        if (orders.Select(x => x.Currency).Distinct().Count() > 1)
        {
            throw new ValidationException("Nalozi na jednoj fakturi moraju biti u istoj valuti.");
        }

        var issue = request.IssueDate ?? Today;
        var (net, vat, total) = InvoiceMath.Totals(orders.Select(x => (1m, x.Price)), request.VatRate);
        var issuer = await IssuerAsync(companyId, ct);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var sequence = (await db.Invoices.Where(x => x.CompanyId == companyId && x.Year == issue.Year).MaxAsync(x => (int?)x.Sequence, ct) ?? 0) + 1;
        var invoice = new Invoice
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            Year = issue.Year,
            Sequence = sequence,
            Number = InvoiceMath.Number(issue.Year, sequence),
            CustomerId = customer.Id,
            CustomerName = customer.Name,
            CustomerTaxId = customer.TaxId,
            CustomerRegistrationNumber = customer.RegistrationNumber,
            CustomerAddress = string.Join(", ", new[] { customer.Address, string.Join(" ", new[] { customer.PostalCode, customer.City }.Where(x => !string.IsNullOrWhiteSpace(x))), customer.CountryCode }
                .Where(x => !string.IsNullOrWhiteSpace(x))),
            IssueDate = issue,
            ServiceDate = request.ServiceDate ?? DateOnly.FromDateTime(DisplayFormat.Local(orders.Max(x => x.DoneAt)).DateTime),
            DueDate = issue.AddDays(customer.PaymentDays),
            Currency = orders[0].Currency,
            VatRate = request.VatRate,
            VatExemptionNote = request.VatRate == 0 ? Clean(request.VatExemptionNote) ?? InvoiceMath.InternationalTransportNote : null,
            NetAmount = net,
            VatAmount = vat,
            TotalAmount = total,
            Note = Clean(request.Note) ?? Clean(issuer.InvoiceNote),
            CreatedAt = DateTimeOffset.UtcNow,
            CreatedByUserId = current.UserId,
        };
        db.Invoices.Add(invoice);
        var position = 1;
        foreach (var order in orders)
        {
            db.InvoiceLines.Add(new InvoiceLine
            {
                Id = Guid.NewGuid(),
                CompanyId = companyId,
                InvoiceId = invoice.Id,
                Position = position++,
                TransportOrderId = order.Id,
                Description = string.IsNullOrWhiteSpace(order.Route) ? $"Usluga prevoza robe, nalog {order.OrderNumber}" : $"Usluga prevoza robe, nalog {order.OrderNumber}: {order.Route}",
                Quantity = 1,
                UnitPrice = order.Price,
                Amount = InvoiceMath.Round(order.Price),
            });
        }

        audit.Add("Invoice.Create", nameof(Invoice), invoice.Id, new { invoice.Number, invoice.CustomerName, invoice.TotalAmount, invoice.Currency, Orders = orders.Count });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return invoice;
    }

    public async Task<InvoiceDocument?> DocumentAsync(Guid id, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        RequireFinance();
        var invoice = await db.Invoices.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == id, ct);
        if (invoice is null) return null;
        var lines = await db.InvoiceLines.AsNoTracking().Where(x => x.InvoiceId == id).OrderBy(x => x.Position).ToListAsync(ct);
        var issuer = await IssuerAsync(companyId, ct);
        return new InvoiceDocument(invoice, lines, issuer, InvoiceMath.Overdue(invoice.Status, invoice.DueDate, Today));
    }

    private async Task<Company> IssuerAsync(Guid companyId, CancellationToken ct)
    {
        var profile = await db.TransporterProfiles.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.IsActive && x.IsInvoiceIssuer)
            .OrderBy(x => x.Name)
            .FirstOrDefaultAsync(ct);
        if (profile is null)
        {
            return await db.Companies.AsNoTracking().SingleAsync(x => x.Id == companyId, ct);
        }

        return new Company
        {
            Id = companyId,
            Name = profile.Name,
            LegalName = profile.LegalName,
            TaxNumber = profile.TaxNumber,
            CountryCode = profile.CountryCode,
            Address = profile.Address,
            City = profile.City,
            PostalCode = profile.PostalCode,
            DispatchPhone = profile.DispatchPhone,
            RegistrationNumber = profile.RegistrationNumber,
            BankAccount = profile.BankAccount,
            Email = profile.Email,
            InvoiceNote = profile.InvoiceNote,
            IsActive = true,
        };
    }

    public async Task SetStatusAsync(Guid id, InvoiceStatus status, DateOnly? paidDate, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        RequireFinance();
        var invoice = await db.Invoices.SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == id, ct)
                      ?? throw new NotFoundException("NotFound", "Faktura nije pronađena.");
        if (invoice.Status == InvoiceStatus.Cancelled)
        {
            throw new ConflictException("Conflict", "Stornirana faktura se ne menja; izdajte novu.");
        }

        var old = new { Status = invoice.Status.ToString(), invoice.PaidDate };
        invoice.Status = status;
        invoice.PaidDate = status == InvoiceStatus.Paid ? paidDate ?? Today : null;
        audit.Add(status switch
        {
            InvoiceStatus.Paid => "Invoice.Paid",
            InvoiceStatus.Cancelled => "Invoice.Cancel",
            _ => "Invoice.Unpaid",
        }, nameof(Invoice), invoice.Id, new { invoice.Number, Status = status.ToString(), invoice.PaidDate }, old);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The customers that have delivered orders not invoiced yet (for "Nova faktura").</summary>
    public async Task<IReadOnlyList<(Guid Id, string Name, int Orders)>> CustomersToInvoiceAsync(CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        RequireFinance();
        var invoiced = InvoicedOrderIds(companyId);
        var completedTripOrderIds = db.Trips.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.Status == TripStatus.Completed)
            .Select(x => x.TransportOrderId);
        var counts = await db.TransportOrders.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.CustomerId != null && x.Status != TransportOrderStatus.Draft
                        && x.Status != TransportOrderStatus.Cancelled
                        && (Done.Contains(x.Status) || completedTripOrderIds.Contains(x.Id))
                        && x.TransportPrice > 0 && !invoiced.Contains(x.Id))
            .GroupBy(x => x.CustomerId!.Value)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        var ids = counts.Select(x => x.Id).ToList();
        var names = await db.Customers.AsNoTracking().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        return counts.Select(x => (x.Id, names.GetValueOrDefault(x.Id, "?"), x.Count)).OrderBy(x => x.Item2).ToList();
    }

    private IQueryable<Guid> InvoicedOrderIds(Guid companyId)
        => from line in db.InvoiceLines
           join invoice in db.Invoices on line.InvoiceId equals invoice.Id
           where invoice.CompanyId == companyId && invoice.Status != InvoiceStatus.Cancelled && line.TransportOrderId != null
           select line.TransportOrderId!.Value;

    // "Beograd – Minhen": first loading place to last unloading place.
    private async Task<Dictionary<Guid, string>> RoutesAsync(Guid companyId, List<Guid> orderIds, CancellationToken ct)
    {
        var stops = await db.TransportStops.AsNoTracking()
            .Where(x => x.CompanyId == companyId && orderIds.Contains(x.TransportOrderId))
            .Select(x => new { x.TransportOrderId, x.Sequence, x.Type, x.City, x.Name })
            .ToListAsync(ct);
        return stops.GroupBy(x => x.TransportOrderId).ToDictionary(g => g.Key, g =>
        {
            var ordered = g.OrderBy(x => x.Sequence).ToList();
            var from = ordered.FirstOrDefault(x => x.Type is TransportStopType.Loading or TransportStopType.LoadingAndUnloading) ?? ordered.First();
            var to = ordered.LastOrDefault(x => x.Type is TransportStopType.Unloading or TransportStopType.LoadingAndUnloading) ?? ordered.Last();
            string Place(string? city, string name) => string.IsNullOrWhiteSpace(city) ? name : city;
            return $"{Place(from.City, from.Name)} – {Place(to.City, to.Name)}";
        });
    }
}
