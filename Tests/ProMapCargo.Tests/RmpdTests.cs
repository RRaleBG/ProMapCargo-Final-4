using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Rmpd;
using ProMapCargo.Api.Services.Sent;

namespace ProMapCargo.Tests;

/// <summary>
/// RMPD notifications: the XML must pass the official schemas (docs/sent/rmpd-xsd), the planner
/// never registers the same carriage twice, and an order to Poland fills its own notification.
/// </summary>
public class RmpdTests
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.Utc;
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 15);

    private static SentSettings Settings() => new()
    {
        Enabled = true, Username = "user", Password = "protected", CarrierName = "Prevoz Đorđević d.o.o. Požega", IdentityType = "INNY",
        IdentityNumber = "100000001", Street = "Milićevo Selo", HouseNumber = "bb", City = "Požega", PostalCode = "31210", Country = "RS",
        FailoverEmail = "dispecer@example.com", SignerFirstName = "Petar", SignerLastName = "Petrović",
    };

    private static readonly TransportPermit Permit = new()
    {
        Id = Guid.NewGuid(), Number = "9289444", Country = "RS", ValidFrom = new DateOnly(2026, 9, 18), ValidTo = new DateOnly(2026, 12, 31),
    };

    private static TransportStop Stop(int sequence, TransportStopType type, string country, string name, string address, string city, double lat, double lon)
        => new() { Sequence = sequence, Type = type, CountryCode = country, Name = name, Address = address, City = city, Latitude = lat, Longitude = lon };

    /// <summary>The carriage of the developer's confirmation: loading at Mokiny, unloading in Serbia.</summary>
    private static List<TransportStop> PolandToSerbia() =>
    [
        Stop(1, TransportStopType.Loading, "PL", "Drvo Sp. z o.o.", "Mokiny 22, 11-010 Mokiny", "Mokiny", 53.796254, 20.700168),
        Stop(2, TransportStopType.Unloading, "RS", "Podovi doo", "Industrijska 1, 21400 Bačka Palanka", "Bačka Palanka", 45.25, 19.39),
    ];

    private static RmpdDeclaration Complete()
    {
        var d = RmpdDetector.Prefill(Guid.NewGuid(), new TransportOrder { Id = Guid.NewGuid() }, PolandToSerbia(), null, "RS", [Permit], Today);
        d.DocumentNumber = "311981";
        d.Exit = new RmpdBorder { Place = "Barwinek - Vyšný Komárnik", Road = "DK19", Province = "18", Latitude = 49.43, Longitude = 21.7 };
        return d;
    }

    private static RmpdPlan Plan(RmpdDeclaration d, string plate = "PZ 047-BV", int startInDays = 1, string? key = null, SentSettings? settings = null,
        TransportOrderStatus order = TransportOrderStatus.Assigned)
        => RmpdPlanner.Plan(d, settings ?? Settings(), key, new TransportOrder { Status = order },
            new Trip { PlannedStartAt = Now.AddDays(startInDays), PlannedArrivalAt = Now.AddDays(startInDays + 2) },
            new Vehicle { Registration = plate, SentGeoLocatorNumber = "U24-SP25KK-8" }, new Vehicle { Registration = "AB 490-PZ" },
            d.PermitType == RmpdPermitType.NotObliged ? null : Permit, Now, Zone);

    [Fact]
    public void Order_from_Poland_fills_the_notification()
    {
        var d = Complete();
        Assert.Equal("PL", d.CountryLoad);
        Assert.Equal("RS", d.CountryUnload);
        Assert.Equal(RmpdTransportType.Bilateral, d.TransportType);
        Assert.Equal(("Mokiny", "22", "11-010", "28"), (d.StartInPoland.Street, d.StartInPoland.HouseNumber, d.StartInPoland.PostalCode, d.StartInPoland.Province));
        Assert.Equal(Permit.Id, d.PermitId);
        Assert.Equal(RmpdStep.Register, Plan(d).Step);
    }

    [Fact]
    public void Registration_passes_the_official_schema() => AssertValid(RmpdXmlBuilder.Build(Plan(Complete()).Notification!));

    [Fact]
    public void Update_and_cancellation_pass_the_official_schema()
    {
        AssertValid(RmpdXmlBuilder.Build(Plan(Complete()).Notification!, "RMPD20260930002004", "KD-78CL"));
        AssertValid(RmpdXmlBuilder.Cancel("RMPD20260930002004", "KD-78CL", "Prevoz se ne obavlja", "PMC-1", "Petar", "Petrović"));
    }

    [Fact]
    public void Empty_transit_without_a_permit_passes_the_official_schema()
    {
        var d = Complete();
        d.Loaded = false;
        d.CountryLoad = "RS";
        d.CountryUnload = "DE";
        d.TransportType = RmpdTransportType.Transit;
        d.PermitType = RmpdPermitType.NotObliged;
        d.NotObligedLegalBase = "osnov";
        d.Entry = new RmpdBorder { Place = "Barwinek", Road = "DK19" };
        var xml = RmpdXmlBuilder.Build(Plan(d).Notification!);
        AssertValid(xml);
        Assert.DoesNotContain(xml.Descendants(), e => e.Name.LocalName is "GoodsSender" or "TransportDocuments" or "PermissionHeader" or "StartInsidePL");
    }

    [Theory]
    [InlineData("Požega, Đorđević", "Pozega, Djordjevic")]
    [InlineData("Vyšný Komárnik", "Vysný Komárnik")]
    [InlineData("Świecko Łódź", "Świecko Łódź")]
    [InlineData("Пожега", "Pozega")]
    public void Text_keeps_only_letters_RMPD_takes(string text, string expected) => Assert.Equal(expected, RmpdXmlBuilder.Text(text).Replace("ć", "c"));

    [Fact]
    public void Missing_data_is_named_and_nothing_is_sent()
    {
        var d = Complete();
        d.DocumentNumber = null;
        d.Exit = new RmpdBorder();
        var plan = Plan(d);
        Assert.Equal(RmpdStep.NeedsData, plan.Step);
        Assert.Contains(plan.Missing, m => m.Contains("CMR"));
        Assert.Contains(plan.Missing, m => m.Contains("izlaska"));
    }

    [Fact]
    public void Start_more_than_nine_days_ahead_waits()
    {
        Assert.Equal(RmpdStep.Register, Plan(Complete(), startInDays: 9).Step);
        Assert.Equal(RmpdStep.Wait, Plan(Complete(), startInDays: 10).Step);
    }

    [Fact]
    public void Past_start_registers_from_today()
    {
        var plan = Plan(Complete(), startInDays: -1);
        Assert.Equal(RmpdStep.Register, plan.Step);
        Assert.Equal(Today, plan.Notification!.StartDate);
    }

    [Fact]
    public void Sent_notification_is_only_polled_even_when_data_changed_or_is_missing()
    {
        var d = Complete();
        d.Status = RmpdDeclarationStatus.Sent;
        d.SentDataHash = "old";
        d.LastSentAt = Now.AddDays(-5);
        Assert.Equal(RmpdStep.Poll, Plan(d).Step);
        d.DocumentNumber = null;
        Assert.Equal(RmpdStep.Poll, Plan(d).Step);
    }

    [Fact]
    public void Registered_notification_is_updated_only_when_the_trip_changes()
    {
        var d = Complete();
        d.Status = RmpdDeclarationStatus.Registered;
        d.RmpdNumber = "RMPD20261215000001";
        d.RegisteredAt = Now;
        d.SentDataHash = Plan(d, key: "KD-78CL").Hash;
        Assert.Equal(RmpdStep.Nothing, Plan(d, key: "KD-78CL").Step);
        Assert.Equal(RmpdStep.Update, Plan(d, plate: "PZ 025-OU", key: "KD-78CL").Step);
        Assert.Equal(RmpdStep.Complete, Plan(d, key: "KD-78CL", order: TransportOrderStatus.Delivered).Step);

        d.SentDataHash = RmpdPlanner.ManualHash;
        Assert.Equal(RmpdStep.Nothing, Plan(d, plate: "PZ 025-OU", key: "KD-78CL").Step);
    }

    [Fact]
    public void Nothing_is_sent_while_sending_is_off()
    {
        var off = Settings();
        off.Enabled = false;
        Assert.Equal(RmpdStep.NeedsData, Plan(Complete(), settings: off).Step);
    }

    [Theory]
    [InlineData("RS", "PL", RmpdTransportType.Bilateral)]
    [InlineData("PL", "DE", RmpdTransportType.ThirdCountry)]
    [InlineData("RS", "DE", RmpdTransportType.Transit)]
    [InlineData("PL", "PL", RmpdTransportType.Cabotage)]
    public void Type_of_carriage(string load, string unload, RmpdTransportType expected) => Assert.Equal(expected, RmpdDetector.TransportType(load, unload, "RS"));

    [Fact]
    public void Kosovo_goes_out_with_the_customs_code()
    {
        Assert.Equal("XK", RmpdDetector.CountryCode("rk"));
        var d = Complete();
        d.CountryUnload = "RK";
        Assert.Contains(RmpdXmlBuilder.Build(Plan(d).Notification!).Descendants(), e => e.Value == "XK");
    }

    [Fact]
    public void Poland_is_recognised_from_the_route_and_the_distance()
    {
        Assert.True(PolandGeo.Contains(52.23, 21.01));
        Assert.True(PolandGeo.Contains(50.06, 19.94));
        Assert.False(PolandGeo.Contains(44.82, 20.46));
        Assert.False(PolandGeo.Contains(50.08, 14.43));
        Assert.Equal(0, PolandGeo.DistanceKm(52.23, 21.01));
        Assert.InRange(PolandGeo.DistanceKm(49.30, 21.60), 5, 20); // Svidník, on the road to Barwinek
        Assert.True(PolandGeo.DistanceKm(44.82, 20.46) > 400);

        var serbia = new[] { Stop(1, TransportStopType.Loading, "RS", "A", "", "Beograd", 44.8, 20.4), Stop(2, TransportStopType.Unloading, "DE", "B", "", "Berlin", 52.5, 13.4) };
        Assert.False(RmpdDetector.InvolvesPoland(serbia, null));
        var route = RmpdDetector.RoutePoints("""{"type":"LineString","coordinates":[[20.4,44.8],[21.7,49.2],[21.7,49.6],[19.0,50.3],[15.2,51.2],[13.4,52.5]]}""");
        Assert.Equal(6, route.Count);
        Assert.True(RmpdDetector.InvolvesPoland(serbia, route));
        var d = RmpdDetector.Prefill(Guid.NewGuid(), new TransportOrder(), serbia, route, "RS", [], Today);
        Assert.StartsWith("Barwinek", d.Entry.Place);
        Assert.StartsWith("Jędrzychowice", d.Exit.Place);
    }

    [Fact]
    public void Answers_give_the_number_and_the_key_or_the_refusal()
    {
        static PuescDocument Doc(string xml) { var x = XDocument.Parse(xml); return new PuescDocument(x.Root!.Name.LocalName, x); }

        var ok = RmpdAnswers.Interpret([Doc("""
            <RMPD_110><RmpdNumber>RMPD20260930002004</RmpdNumber><CarrierKey>KD-78CL</CarrierKey>
            <RegisteredRmpdInfo><RmpdStatus>COMPLETE</RmpdStatus></RegisteredRmpdInfo></RMPD_110>
            """)]);
        Assert.Equal((RmpdDeclarationStatus.Registered, "RMPD20260930002004", "KD-78CL", "COMPLETE"), (ok!.Status, ok.RmpdNumber, ok.CarrierKey, ok.RemoteStatus));

        var no = RmpdAnswers.Interpret([Doc("""
            <RMPD_500><ListOfMessages><CodeOfMessage>12</CodeOfMessage><Message>Bledny lokalizator</Message></ListOfMessages>
            <TypeOfNotification>0</TypeOfNotification></RMPD_500>
            """)]);
        Assert.Equal(RmpdDeclarationStatus.Rejected, no!.Status);
        Assert.Contains("12: Bledny lokalizator", no.Message);
        Assert.Null(RmpdAnswers.Interpret([]));
    }

    private static void AssertValid(XDocument doc)
    {
        var schemas = new XmlSchemaSet { XmlResolver = new XmlUrlResolver() };
        schemas.Add(null, Path.Combine(AppContext.BaseDirectory, "rmpd-xsd", doc.Root!.Name.LocalName + ".xsd"));
        var errors = new List<string>();
        doc.Validate(schemas, (_, e) => errors.Add(e.Message), addSchemaInfo: true);
        Assert.Empty(errors);
        Assert.Equal(XmlSchemaValidity.Valid, doc.Root.GetSchemaInfo()?.Validity);
    }
}
