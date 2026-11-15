using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.DriverApp;

namespace ProMapCargo.Tests;

public class DriverTripHistoryTests
{
    private static (Trip Trip, TransportOrder Order, TransportStop[] Stops) Finished(string number, decimal? price, decimal? percent, string currency, params (TransportStopType Type, string City, string Country)[] stops)
    {
        var order = new TransportOrder { Id = Guid.NewGuid(), OrderNumber = "N-" + number, TransportPrice = price, DriverEarningPercent = percent, Currency = currency };
        var trip = new Trip { Id = Guid.NewGuid(), TripNumber = number, TransportOrderId = order.Id, Status = TripStatus.Completed, CompletedAt = DateTimeOffset.UtcNow };
        return (trip, order, stops.Select((s, i) => new TransportStop { Id = Guid.NewGuid(), TransportOrderId = order.Id, Sequence = i + 1, Type = s.Type, City = s.City, Name = s.City, CountryCode = s.Country }).ToArray());
    }

    private static DriverTripHistory Build(params (Trip Trip, TransportOrder Order, TransportStop[] Stops)[] trips)
        => DriverTripHistoryBuilder.Build(
            trips.Select(x => x.Trip).ToList(),
            trips.ToDictionary(x => x.Order.Id, x => x.Order),
            trips.SelectMany(x => x.Stops).ToList());

    [Fact]
    public void EarningIsTheDriversShareAndTheAverageIsPerCurrency()
    {
        var history = Build(
            Finished("1", 6600m, 16m, "EUR", (TransportStopType.Loading, "Novi Sad", "RS"), (TransportStopType.Unloading, "Geteborg", "SE")),
            Finished("2", 2000m, 10m, "EUR", (TransportStopType.Loading, "Niš", "RS"), (TransportStopType.Unloading, "Beč", "AT")),
            Finished("3", 120000m, 10m, "RSD", (TransportStopType.Loading, "Beograd", "RS"), (TransportStopType.Unloading, "Subotica", "RS")));

        Assert.Equal(3, history.Trips);
        var eur = history.Earnings[0];
        Assert.Equal(("EUR", 1256m, 2, 628m), (eur.Currency, eur.Total, eur.Trips, eur.Average));
        Assert.Equal(12000m, history.Earnings.Single(x => x.Currency == "RSD").Average);

        var first = history.Items[0];
        Assert.Equal(1056m, first.Earning);
        Assert.Equal(628m, first.AverageEarning);
        Assert.Equal("Novi Sad", first.LoadingPlace);
        Assert.Equal("Geteborg", first.UnloadingPlace);
        Assert.Equal(["Srbija", "Švedska"], first.Countries);
    }

    [Fact]
    public void TripWithoutPriceHasNoEarningAndDoesNotLowerTheAverage()
    {
        var history = Build(
            Finished("1", 1000m, 20m, "EUR", (TransportStopType.Loading, "Niš", "RS"), (TransportStopType.Unloading, "Sofija", "BG")),
            Finished("2", null, null, "EUR", (TransportStopType.Loading, "Niš", "RS"), (TransportStopType.Unloading, "Skoplje", "MK")));

        Assert.Null(history.Items[1].Earning);
        Assert.Equal(200m, history.Earnings.Single().Average);
        Assert.Equal(1, history.Earnings.Single().Trips);
        // The trip without an earning still shows what the driver usually earns.
        Assert.Equal(200m, history.Items[1].AverageEarning);
    }

    [Fact]
    public void RunningTripIsListedButCountsInNoTotal()
    {
        var running = Finished("9", 5000m, 10m, "EUR", (TransportStopType.Loading, "Niš", "RS"), (TransportStopType.Unloading, "Minhen", "DE"));
        running.Trip.Status = TripStatus.Active;
        running.Trip.CompletedAt = null;
        var history = Build(
            running,
            Finished("1", 1000m, 20m, "EUR", (TransportStopType.Loading, "Niš", "RS"), (TransportStopType.Unloading, "Sofija", "BG")));

        Assert.Equal(1, history.Trips);
        Assert.Equal(200m, history.Earnings.Single().Total);
        Assert.True(history.Items[0].InProgress);
        Assert.Equal(500m, history.Items[0].Earning);
        Assert.False(history.Items[1].InProgress);
    }

    [Fact]
    public void NoTripsGivesAnEmptyHistory()
    {
        var history = Build();
        Assert.Equal(0, history.Trips);
        Assert.Empty(history.Earnings);
        Assert.Empty(history.Items);
    }
}
