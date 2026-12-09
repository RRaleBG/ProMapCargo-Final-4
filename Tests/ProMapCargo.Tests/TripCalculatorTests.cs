using ProMapCargo.Api.Services.Transport;

namespace ProMapCargo.Tests;

/// <summary>Trip calculation before accepting an order (W6).</summary>
public class TripCalculatorTests
{
    private static TripCalculationInput Belgrade_Zagreb(decimal? price = null) => new()
    {
        DistanceKm = 400,
        DrivingHours = 5,
        CountryKm = new Dictionary<string, double> { ["RS"] = 120, ["HR"] = 280 },
        ConsumptionLPer100Km = 30,
        FuelPricePerLiter = 1.5m,
        TollPerKm = new Dictionary<string, decimal> { ["RS"] = 0.15m, ["HR"] = 0.2m },
        DriverCostPerDay = 80,
        OtherWorkHours = 3,
        OtherCosts = 20,
        Price = price,
        TargetMarginPercent = 15,
    };

    [Fact]
    public void Costs_are_fuel_tolls_per_country_driver_and_other()
    {
        var result = TripCalculator.Calculate(Belgrade_Zagreb());

        Assert.Equal(1, result.Days);
        Assert.Equal(120, result.FuelLiters);
        Assert.Equal(180m, result.Lines.Single(l => l.Label == "Gorivo").Amount);
        Assert.Equal(56m, result.Lines.Single(l => l.Label == "Putarina Hrvatska").Amount);
        Assert.Equal(18m, result.Lines.Single(l => l.Label == "Putarina Srbija").Amount);
        Assert.Equal(80m, result.Lines.Single(l => l.Label == "Vozač (dnevnice)").Amount);
        Assert.Equal(354m, result.TotalCost);
        Assert.Equal(407.10m, result.SuggestedPrice);
        Assert.Null(result.Profit);
    }

    [Fact]
    public void The_offered_price_gives_profit_margin_and_price_per_km()
    {
        var result = TripCalculator.Calculate(Belgrade_Zagreb(600));

        Assert.Equal(246m, result.Profit);
        Assert.Equal(41.0m, result.MarginPercent);
        Assert.Equal(1.5m, result.PricePerKm);
    }

    [Fact]
    public void Reported_trip_costs_are_included_in_total_and_profit()
    {
        var result = TripCalculator.Calculate(Belgrade_Zagreb(600) with { ReportedCosts = 20 });

        Assert.Equal(20m, result.Lines.Single(line => line.Label == "Već prijavljeni troškovi").Amount);
        Assert.Equal(374m, result.TotalCost);
        Assert.Equal(226m, result.Profit);
        Assert.Equal(430.10m, result.SuggestedPrice);
    }

    [Fact]
    public void The_drivers_share_of_the_price_is_the_cost_when_the_order_has_a_percent()
    {
        // 16 % of 8.600 € is the driver's pay, not a day rate.
        var result = TripCalculator.Calculate(Belgrade_Zagreb(8600) with
        {
            DriverEarning = 1376m,
            DriverEarningPercent = 16m,
            DriverCostPerDay = 0m,
        });

        var share = result.Lines.Single(line => line.Label == "Zarada vozača");
        Assert.Equal(1376m, share.Amount);
        Assert.Equal("16 % od 8.600,00 €", share.Detail);
        Assert.DoesNotContain(result.Lines, line => line.Label == "Vozač (dnevnice)");
        Assert.Equal(1650m, result.TotalCost);
        Assert.Equal(6950m, result.Profit);
    }

    [Fact]
    public void A_per_diem_entered_on_top_of_the_share_is_added_separately()
    {
        var result = TripCalculator.Calculate(Belgrade_Zagreb(8600) with
        {
            DriverEarning = 1376m,
            DriverEarningPercent = 16m,
            DriverCostPerDay = 80m,
        });

        Assert.Equal(80m, result.Lines.Single(line => line.Label == "Dnevnice").Amount);
        Assert.Equal(1730m, result.TotalCost);
    }

    [Fact]
    public void A_long_trip_takes_days_by_the_9_hour_rule_with_rests()
    {
        var result = TripCalculator.Calculate(new TripCalculationInput { DistanceKm = 1500, DrivingHours = 20, OtherWorkHours = 3 });

        Assert.Equal(3, result.Days);
        // 20 h driving + 4 breaks of 45 min + 3 h work + 2 daily rests of 11 h.
        Assert.Equal(48.0, result.TotalHours);
    }

    [Fact]
    public void An_empty_return_adds_its_km_and_time()
    {
        var result = TripCalculator.Calculate(Belgrade_Zagreb() with { EmptyReturnKm = 100 });

        Assert.Equal(500, result.DistanceKm);
        Assert.Equal(6.25, result.DrivingHours);
        Assert.Equal(150, result.FuelLiters);
    }
}

/// <summary>The customer's tracking link (W5).</summary>
public class TrackingTokenTests
{
    [Fact]
    public void A_token_is_43_url_safe_characters_and_never_the_same()
    {
        var a = OrderTrackingService.NewToken();
        var b = OrderTrackingService.NewToken();

        Assert.Equal(43, a.Length);
        Assert.Matches("^[A-Za-z0-9_-]+$", a);
        Assert.NotEqual(a, b);
    }
}
