using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Sent;

namespace ProMapCargo.Tests;

/// <summary>
/// Polish SENT automation: the supplement XML must pass the official PUESC schemas (docs/sent/xsd),
/// the planner decides send / resend / poll / wait, and SENT's answers become a status.
/// </summary>
public class SentTests
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.Utc;
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);

    private static SentSettings Settings() => new()
    {
        CompanyId = Guid.NewGuid(),
        Enabled = true,
        Username = "puesc-user",
        Password = "protected",
        CarrierName = "ProMap Transport d.o.o.",
        IdentityType = "VAT UE",
        IdentityNumber = "RS123456789",
        Street = "Bulevar oslobođenja",
        HouseNumber = "12",
        City = "Beograd",
        PostalCode = "11000",
        Country = "RS",
        FailoverEmail = "dispecer@example.com",
        SignerFirstName = "Petar",
        SignerLastName = "Petrović",
    };

    private static SentDeclaration Declaration(SentKind kind = SentKind.Import) => new()
    {
        Id = Guid.NewGuid(),
        Kind = kind,
        SentNumber = "SENT20261214000123",
        DocumentNumber = "CMR 4471",
        BorderPlace = kind == SentKind.Import ? "Kukuryki" : null,
        BorderRoad = kind == SentKind.Import ? "A2" : null,
        Status = SentDeclarationStatus.Ready,
    };

    private static TransportOrder Order(TransportOrderStatus status = TransportOrderStatus.Assigned)
        => new() { Id = Guid.NewGuid(), OrderNumber = "N-100", Status = status };

    private static Trip Trip() => new()
    {
        Id = Guid.NewGuid(),
        Status = TripStatus.Planned,
        PlannedStartAt = new DateTimeOffset(2026, 12, 15, 6, 0, 0, TimeSpan.Zero),
        PlannedArrivalAt = new DateTimeOffset(2026, 12, 17, 18, 0, 0, TimeSpan.Zero),
    };

    private static Vehicle Truck(string registration = "BG 123-AB") => new()
    {
        Id = Guid.NewGuid(),
        Registration = registration,
        SentGeoLocatorNumber = "Z01-AB12CE-3",
    };

    private static Vehicle Trailer() => new() { Id = Guid.NewGuid(), Registration = "BG 987-XY" };

    private static SentPlan Plan(SentDeclaration d, Vehicle? truck = null, TransportOrder? order = null, Trip? trip = null, SentSettings? settings = null)
        => SentPlanner.Plan(d, settings ?? Settings(), "KD-12AX", order ?? Order(), trip ?? Trip(), truck ?? Truck(), Trailer(), Now, Zone);

    [Theory]
    [InlineData(SentKind.Import)]
    [InlineData(SentKind.Export)]
    public void Supplement_passes_the_official_schema(SentKind kind)
    {
        var plan = Plan(Declaration(kind));
        Assert.Equal(SentStep.Send, plan.Step);

        var doc = SentXmlBuilder.Build(plan.Supplement!);
        var errors = Validate(doc, SentXmlBuilder.MessageName(kind));

        Assert.Empty(errors);
        Assert.Equal(SentXmlBuilder.MessageName(kind), doc.Root!.Name.LocalName);
        Assert.Contains(doc.Descendants(), e => e.Name.LocalName == "TruckOrTrainNumber" && e.Value == "BG123AB");
        Assert.Contains(doc.Descendants(), e => e.Name.LocalName == "TrailerOrWagonNumber" && e.Value == "BG987XY");
        Assert.Contains(doc.Descendants(), e => e.Name.LocalName == "StartTransportDate" && e.Value == "2026-12-15");
    }

    [Fact]
    public void Schema_check_catches_a_broken_supplement()
    {
        // Proves the validation is real: an unmatched namespace would otherwise pass silently.
        var doc = SentXmlBuilder.Build(Plan(Declaration()).Supplement!);
        doc.Root!.Elements().First(e => e.Name.LocalName == "SentNumber").Remove();

        Assert.NotEmpty(Validate(doc, "SENT_202"));
    }

    [Fact]
    public void Missing_data_is_listed_and_nothing_is_sent()
    {
        var truck = Truck();
        truck.SentGeoLocatorNumber = null;
        var d = Declaration();
        d.BorderPlace = null;
        var settings = Settings();
        settings.Password = null;

        var plan = Plan(d, truck, settings: settings);

        Assert.Equal(SentStep.NeedsData, plan.Step);
        Assert.Null(plan.Supplement);
        Assert.Contains(plan.Missing, m => m.Contains("PUESC"));
        Assert.Contains(plan.Missing, m => m.Contains("lokatora"));
        Assert.Contains(plan.Missing, m => m.Contains("granični prelaz"));
    }

    [Fact]
    public void Switched_off_automation_waits()
    {
        var settings = Settings();
        settings.Enabled = false;

        var plan = Plan(Declaration(), settings: settings);

        Assert.Equal(SentStep.NeedsData, plan.Step);
        Assert.Contains(plan.Missing, m => m.Contains("nije uključena"));
    }

    [Fact]
    public void Sent_supplement_is_polled_and_sent_again_when_the_truck_changes()
    {
        var d = Declaration();
        var first = Plan(d);
        d.Status = SentDeclarationStatus.Sent;
        d.SentDataHash = first.Hash;
        d.LastSentAt = Now.AddMinutes(-10);

        Assert.Equal(SentStep.Poll, Plan(d).Step);
        Assert.Equal(SentStep.Send, Plan(d, Truck("NS 555-CC")).Step);
    }

    [Fact]
    public void Confirmed_stays_confirmed_until_the_data_changes()
    {
        var d = Declaration();
        var first = Plan(d);
        d.Status = SentDeclarationStatus.Confirmed;
        d.SentDataHash = first.Hash;

        Assert.Equal(SentStep.Nothing, Plan(d).Step);
        Assert.Equal(SentStep.Send, Plan(d, Truck("NS 555-CC")).Step);
    }

    [Fact]
    public void Failed_send_waits_for_the_retry_delay()
    {
        var d = Declaration();
        var first = Plan(d);
        d.Status = SentDeclarationStatus.Failed;
        d.SentDataHash = first.Hash;
        d.Attempts = 2;
        d.LastSentAt = Now.AddMinutes(-3);

        Assert.Equal(SentStep.Nothing, Plan(d).Step);

        d.LastSentAt = Now.AddMinutes(-11);
        Assert.Equal(SentStep.Send, Plan(d).Step);
    }

    [Theory]
    [InlineData(TransportOrderStatus.Cancelled)]
    [InlineData(TransportOrderStatus.Closed)]
    [InlineData(TransportOrderStatus.Delivered)]
    public void Finished_order_sends_nothing(TransportOrderStatus status)
        => Assert.Equal(SentStep.Nothing, Plan(Declaration(), order: Order(status)).Step);

    [Theory]
    [InlineData("SENT20261214000123", true)]
    [InlineData("SENT2026121400012", false)]
    [InlineData("sent20261214000123", false)]
    public void Sent_number_format(string value, bool ok) => Assert.Equal(ok, SentXmlBuilder.IsSentNumber(value));

    [Theory]
    [InlineData("KD-12AX", true)]
    [InlineData("KD-12AB", false)] // B is not a letter SENT uses in carrier keys.
    [InlineData("KD-02AX", false)]
    public void Carrier_key_format(string value, bool ok) => Assert.Equal(ok, SentXmlBuilder.IsCarrierKey(value));

    [Theory]
    [InlineData("Z01-AB12CE-3", true)]
    [InlineData("z01-ab12ce-3", true)]
    [InlineData("Z01-AB12CD-3", false)] // D is not a letter of SENT locator numbers.
    public void Locator_format(string value, bool ok) => Assert.Equal(ok, SentXmlBuilder.IsGeoLocator(value));

    [Fact]
    public void Answers_confirm_or_refuse()
    {
        var ok = Answer("SENT_211", "<SentStatus>ACTIVE</SentStatus>");
        var refused = Answer("SENT_500", "<ListOfMessages><CodeOfMessage>E123</CodeOfMessage><Message>Nieprawidłowy numer</Message></ListOfMessages>");

        Assert.Null(SentAnswers.Interpret([]));
        Assert.Equal(SentDeclarationStatus.Confirmed, SentAnswers.Interpret([ok])!.Status);

        var verdict = SentAnswers.Interpret([ok, refused])!;
        Assert.Equal(SentDeclarationStatus.Rejected, verdict.Status);
        Assert.Contains("E123: Nieprawidłowy numer", verdict.Message);
    }

    private static PuescDocument Answer(string type, string body)
        => new(type, XDocument.Parse($"<{type} xmlns=\"urn:test\">{body}</{type}>"));

    private static List<string> Validate(XDocument doc, string message)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "sent-xsd");
        var schemas = new XmlSchemaSet { XmlResolver = new XmlUrlResolver() };
        schemas.Add(null, Path.Combine(folder, message + ".xsd"));
        var errors = new List<string>();
        doc.Validate(schemas, (_, e) => errors.Add(e.Message), addSchemaInfo: true);
        Assert.True(doc.Root!.GetSchemaInfo()?.Validity == XmlSchemaValidity.Valid || errors.Count > 0, "The root was not checked against the schema.");
        return errors;
    }
}
