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

    /// <summary>An RMPD_110 the schema accepts, with the fields of the developer's printed confirmation.</summary>
    private static XDocument Confirmation() => XDocument.Parse("""
        <RMPD_110 xmlns="http://www.mf.gov.pl/RMPD/2024/03/18/RMPD_110.xsd" xmlns:t="http://www.mf.gov.pl/RMPD/2024/03/18/PTypes.xsd">
          <RmpdNumber>RMPD20260930002004</RmpdNumber>
          <CarrierKey>KD-78CL</CarrierKey>
          <RegisteredRmpdInfo>
            <t:CreationDate>2026-09-30T12:11:47</t:CreationDate><t:Creator>Petar Petrovic</t:Creator>
            <t:ModificationDate>2026-09-30T10:11:47Z</t:ModificationDate><t:Modifier>Petar Petrovic</t:Modifier>
            <t:ChecksumOfSourceDocument>de472acc71d81a5684f02a8dfc3d0a1c62a24945</t:ChecksumOfSourceDocument>
            <t:RmpdId>1</t:RmpdId><t:RmpdStatus>COMPLETE</t:RmpdStatus>
          </RegisteredRmpdInfo>
          <Carrier>
            <t:TraderInfo><t:TraderName>PREVOZ DOO</t:TraderName><t:TraderIdentityType>INNY</t:TraderIdentityType><t:TraderIdentityNumber>100000001</t:TraderIdentityNumber></t:TraderInfo>
            <t:TraderAddress><t:Street>Milicevo Selo</t:Street><t:HouseNumber>bb</t:HouseNumber><t:City>POZEGA</t:City><t:Country>RS</t:Country><t:PostalCode>31210</t:PostalCode></t:TraderAddress>
          </Carrier>
          <PermissionInfo>
            <t:StartTransportDate>2026-09-30</t:StartTransportDate><t:EndTransportDate>2026-10-02</t:EndTransportDate>
            <t:CountryLoadCode>PL</t:CountryLoadCode><t:CountryUnloadCode>RS</t:CountryUnloadCode><t:Loaded>true</t:Loaded>
            <t:TransportDocuments><t:TypeOfTransportDocument>CMR</t:TypeOfTransportDocument><t:NumberOfTransportDocument>311981</t:NumberOfTransportDocument></t:TransportDocuments>
            <t:TypeOfRoadTransport>BILATERAL_TRANSPORT</t:TypeOfRoadTransport><t:TypeOfPermission>ROAD_PERMISSION</t:TypeOfPermission>
            <t:PermissionHeader><t:PermissionCountry>RS</t:PermissionCountry><t:ValidFrom>2026-09-18</t:ValidFrom><t:ValidTo>2026-12-31</t:ValidTo><t:PermissionNumber>9289444</t:PermissionNumber></t:PermissionHeader>
            <t:JourneyDirection>2</t:JourneyDirection>
            <t:StartEndPlaceJourney>
              <t:ExitFromPoland><t:RoutePlace>Barwinek - Vyzny Komarnik</t:RoutePlace><t:RouteNumber>DK19</t:RouteNumber><t:Province>18</t:Province></t:ExitFromPoland>
              <t:StartInsidePL><t:Street>Mokiny</t:Street><t:HouseNumber>22</t:HouseNumber><t:City>Mokiny</t:City><t:Country>PL</t:Country><t:PostalCode>11-010</t:PostalCode><t:CodeTERC>28</t:CodeTERC><t:Latitude>53.79625386</t:Latitude><t:Longitude>20.700168</t:Longitude></t:StartInsidePL>
            </t:StartEndPlaceJourney>
          </PermissionInfo>
          <MeansOfTransport><t:TruckCountry>RS</t:TruckCountry><t:TruckNumber>PZ047BV</t:TruckNumber><t:TrailerCountry>RS</t:TrailerCountry><t:TrailerNumber>AB490PZ</t:TrailerNumber><t:GeoLocatorNumber>U24-SP25KK-8</t:GeoLocatorNumber></MeansOfTransport>
        </RMPD_110>
        """);

    [Fact]
    public void Confirmation_document_shows_what_the_PUESC_sheet_shows()
    {
        var xml = Confirmation();
        AssertValid(xml);
        var verdict = RmpdAnswers.Interpret([new PuescDocument("RMPD_110", xml)]);
        var d = RmpdDocument.FromAnswer(XDocument.Parse(verdict!.Confirmation!.ToString(SaveOptions.DisableFormatting)), null);
        Assert.True(d.Official);
        Assert.Equal(("RMPD20260930002004", "COMPLETE", "KD-78CL"), (d.Number, d.Status, d.CarrierKey));
        Assert.Equal("2026-09-30 godz.12:11:47", d.Report!.Registered);
        Assert.Equal("2026-09-30 godz.12:11:47", d.Report.Modified);
        Assert.Equal(("Milicevo Selo bb", "31210 POZEGA, RS"), (d.Carrier.Address, d.Carrier.City));
        Assert.Equal(("Bilateral transport", "Disposable permit", "Return journey in accordance with the permit template"), (d.TransportType, d.PermitType, d.JourneyDirection));
        Assert.Equal(new RmpdDocument.Place("Mokiny 22", "11-010 Mokiny, PL", "warmińsko-mazurskie", "28", "53.79625386, 20.700168"), d.Start);
        Assert.Equal(new RmpdDocument.Border("Barwinek - Vyzny Komarnik", "podkarpackie", "DK19", null), d.Exit);
        Assert.Equal(("PZ047BV", "AB490PZ", "U24-SP25KK-8"), (d.TruckNumber, d.TrailerNumber, d.Locator));
    }

    [Fact]
    public void Document_from_our_own_data_is_never_called_official()
    {
        var d = Complete();
        d.RmpdNumber = "RMPD20260930002004";
        var document = RmpdDocument.FromData(d, null, Settings(), null, new Vehicle { Registration = "PZ 047-BV" }, null, Permit);
        Assert.False(document.Official);
        Assert.Null(document.Report);
        Assert.Null(document.Entry);
        Assert.Equal(("Mokiny 22", "PZ047BV", "DK19"), (document.Start!.Address, document.TruckNumber, document.Exit!.Road));
    }

    [Fact]
    public void Confirmation_becomes_a_one_page_pdf_file()
    {
        var pdf = RmpdPdf.Render(RmpdDocument.FromAnswer(Confirmation(), null));
        using var document = PdfSharp.Pdf.IO.PdfReader.Open(new MemoryStream(pdf), PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
        Assert.Equal(1, document.PageCount);
        Assert.Equal("RMPD20260930002004", document.Info.Title);
        if (Environment.GetEnvironmentVariable("RMPD_PDF_OUT") is { Length: > 0 } path)
        {
            File.WriteAllBytes(path, pdf);
        }
    }

    /// <summary>The whole way from RMPD's stored answer to the downloaded file, only for the notification's own company.</summary>
    [Fact]
    public async Task Pdf_is_downloaded_from_the_stored_confirmation()
    {
        var company = Guid.NewGuid();
        var secrets = new SentSecretProtector(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        await using var db = MailTestDb.Create();
        var d = new RmpdDeclaration
        {
            Id = Guid.NewGuid(), CompanyId = company, TransportOrderId = Guid.NewGuid(), RmpdNumber = "RMPD20260930002004",
            ConfirmationXml = secrets.Protect(Confirmation().ToString(SaveOptions.DisableFormatting)),
        };
        db.RmpdDeclarations.Add(d);
        await db.SaveChangesAsync();

        var own = new Api.Pages.Dispatch.RmpdDocumentModel(db, new FakeCurrentUser(Guid.NewGuid(), company), secrets);
        var file = Assert.IsType<Microsoft.AspNetCore.Mvc.FileContentResult>(await own.OnGetFileAsync(d.Id, default));
        Assert.Equal(("application/pdf", "PZ047BV 2026-09-30 RMPD20260930002004.pdf"), (file.ContentType, file.FileDownloadName));
        Assert.Equal("%PDF"u8.ToArray(), file.FileContents[..4]);

        var other = new Api.Pages.Dispatch.RmpdDocumentModel(db, new FakeCurrentUser(Guid.NewGuid(), Guid.NewGuid()), secrets);
        Assert.IsType<Microsoft.AspNetCore.Mvc.NotFoundResult>(await other.OnGetFileAsync(d.Id, default));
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
