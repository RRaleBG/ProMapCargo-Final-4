using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.DriverApp;

/// <summary>
/// "Istorija" on the phone (GET api/driver/history): the driver's finished trips with where
/// they went and what he earned, and his average earning per trip. A trip still running is
/// listed first, marked as such, and counts in no total.
/// </summary>
public sealed record DriverTripHistory(
    // Finished trips.
    int Trips,
    // One entry per currency (no exchange rates in the system), the most used currency first.
    IReadOnlyList<DriverEarningTotal> Earnings,
    IReadOnlyList<DriverTripHistoryItem> Items);

/// <summary>Earnings in one currency: the sum, the number of trips that have an earning and the average per such trip.</summary>
public sealed record DriverEarningTotal(string Currency, decimal Total, int Trips, decimal Average);

public sealed record DriverTripHistoryItem(
    Guid Id,
    string? TripNumber,
    string? OrderNumber,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    // Countries of the stops in the order they were driven, Serbian names ("Srbija", "Švedska").
    IReadOnlyList<string> Countries,
    string? LoadingPlace,
    string? UnloadingPlace,
    // The driver's share of the transport price; null when price or percent was not entered.
    decimal? Earning,
    string Currency,
    // The driver's average per trip in this currency, to compare the trip with.
    decimal? AverageEarning,
    // Active or paused: not finished yet, its earning is not in the totals.
    bool InProgress);

public static class DriverTripHistoryBuilder
{
    /// <param name="trips">The driver's running and completed trips, newest first.</param>
    public static DriverTripHistory Build(
        IReadOnlyList<Trip> trips,
        IReadOnlyDictionary<Guid, TransportOrder> orders,
        IReadOnlyList<TransportStop> stops)
    {
        var stopsByOrder = stops.GroupBy(x => x.TransportOrderId).ToDictionary(g => g.Key, g => g.OrderBy(x => x.Sequence).ToList());

        var rows = trips.Select(trip =>
        {
            var order = orders.GetValueOrDefault(trip.TransportOrderId);
            var own = stopsByOrder.GetValueOrDefault(trip.TransportOrderId) ?? [];
            var loading = own.FirstOrDefault(x => x.Type is TransportStopType.Loading or TransportStopType.LoadingAndUnloading) ?? own.FirstOrDefault();
            var unloading = own.LastOrDefault(x => x.Type is TransportStopType.Unloading or TransportStopType.LoadingAndUnloading) ?? own.LastOrDefault();
            var countries = own
                .Select(x => x.CountryCode?.Trim().ToUpperInvariant())
                .Where(code => !string.IsNullOrEmpty(code))
                .Distinct()
                .Select(code => TruckBans.TruckBanCountries.SerbianName(code!))
                .ToList();
            var currency = string.IsNullOrWhiteSpace(order?.Currency) ? "EUR" : order.Currency.Trim().ToUpperInvariant();
            return (Trip: trip, Order: order, Loading: Place(loading), Unloading: Place(unloading), Countries: countries,
                Earning: order is null ? null : TripFinance.DriverEarning(order), Currency: currency);
        }).ToList();

        var totals = rows
            .Where(x => x.Earning is not null && x.Trip.Status == TripStatus.Completed)
            .GroupBy(x => x.Currency)
            .Select(g => new DriverEarningTotal(g.Key, g.Sum(x => x.Earning!.Value), g.Count(),
                Math.Round(g.Average(x => x.Earning!.Value), 2, MidpointRounding.AwayFromZero)))
            .OrderByDescending(x => x.Trips)
            .ThenBy(x => x.Currency)
            .ToList();
        var averages = totals.ToDictionary(x => x.Currency, x => x.Average);

        return new DriverTripHistory(
            rows.Count(x => x.Trip.Status == TripStatus.Completed),
            totals,
            rows.Select(x => new DriverTripHistoryItem(
                x.Trip.Id,
                x.Trip.TripNumber,
                x.Order?.OrderNumber,
                x.Trip.StartedAt ?? x.Trip.PlannedStartAt,
                x.Trip.CompletedAt,
                x.Countries,
                x.Loading,
                x.Unloading,
                x.Earning,
                x.Currency,
                averages.TryGetValue(x.Currency, out var average) ? average : null,
                x.Trip.Status != TripStatus.Completed)).ToList());
    }

    private static string? Place(TransportStop? stop)
        => stop is null ? null : !string.IsNullOrWhiteSpace(stop.City) ? stop.City : stop.Name;
}
