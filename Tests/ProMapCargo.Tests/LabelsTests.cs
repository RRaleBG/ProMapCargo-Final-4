using ProMapCargo.Api.Infrastructure.Web;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Administration;
using ProMapCargo.Api.Services.Fleet;

namespace ProMapCargo.Tests;

/// <summary>Page titles and the Serbian names shown instead of stored English values.</summary>
public class LabelsTests
{
    [Theory]
    [InlineData("Vozila", "Vozila", "Vozila · ProMap Cargo")]
    [InlineData("Finansije · ProMap Cargo", "Finansije", "Finansije · ProMap Cargo")]
    [InlineData("ProMap Cargo · Usklađenost", "Usklađenost", "Usklađenost · ProMap Cargo")]
    [InlineData("PŽ 047-BV · Detalji vozila", "PŽ 047-BV · Detalji vozila", "PŽ 047-BV · Detalji vozila · ProMap Cargo")]
    [InlineData(null, "ProMap Cargo", "ProMap Cargo")]
    public void Title_without_and_with_the_product_name(string? title, string heading, string document)
    {
        Assert.Equal(heading, PageTitles.Heading(title));
        Assert.Equal(document, PageTitles.Document(title));
    }

    [Fact]
    public void Vehicle_values_in_serbian()
    {
        Assert.Equal("Tegljač", VehicleLabels.Type("Tractor"));
        Assert.Equal(("Aktivno", "active"), VehicleLabels.Status("Active"));
        Assert.Equal("Blokirano", VehicleLabels.Status(VehicleStatus.OutOfService).Label);
        Assert.Equal("Euro 6", VehicleLabels.Euro("euro6"));
        Assert.Null(VehicleLabels.Euro(" "));
        Assert.Equal("Saobraćajna dozvola", VehicleLabels.Document("registration"));
        Assert.Equal("Tahograf", VehicleLabels.Document("tachograph"));
        Assert.Equal("Mali servis", VehicleLabels.LogKind("ServiceMinor"));
    }

    [Fact]
    public void An_itrack_vehicle_named_by_its_registration_is_described_by_its_type()
    {
        Assert.Equal("Tegljač", VehicleLabels.Describe("PŽ 047-BV", null, null, "PŽ 047-BV", VehicleType.Tractor));
        Assert.Equal("Mercedes Actros", VehicleLabels.Describe("PŽ 047-BV", "Mercedes", "Actros", "PŽ 047-BV", VehicleType.Tractor));
    }

    [Fact]
    public void Audit_details_skip_ids_nulls_and_stack_traces()
    {
        var text = AuditLabels.Details("""{"Number":"MOD-1003","Status":"approved","DecisionNote":null,"VehicleId":"c2c8df3d-732f-47c4-8426-4d25934b6d9f","Details":"System.Exception at ..."}""");

        Assert.Equal("Broj: MOD-1003 · Status: odobreno", text);
    }

    [Fact]
    public void Audit_details_name_vehicle_enums()
    {
        var text = AuditLabels.Details("""{"Registration":"PŽ 047-BV","Type":1,"Status":0}""", "Vehicle");

        Assert.Equal("Registracija: PŽ 047-BV · Tip: Tegljač · Status: Aktivno", text);
    }

    [Fact]
    public void Audit_details_write_dates_and_document_types_in_serbian()
    {
        var text = AuditLabels.Details("""{"DocumentType":"technical","Number":null,"ExpiryDate":"2026-10-20"}""");

        Assert.Equal("Vrsta: Tehnički pregled · Važi do: 20.10.2026.", text);
    }

    [Fact]
    public void Audit_filter_finds_stored_actions_by_their_serbian_label()
    {
        Assert.Contains("Moderation.Approve", AuditLabels.ActionsMatching("odobren"));
        Assert.Contains("Vehicle", AuditLabels.EntitiesMatching("vozil"));
    }
}
