using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Invoicing;

namespace ProMapCargo.Tests;

/// <summary>Invoice amounts and numbers (W4).</summary>
public class InvoiceMathTests
{
    [Fact]
    public void Vat_is_taken_on_the_net_total_and_rounded_to_cents()
    {
        var (net, vat, total) = InvoiceMath.Totals([(1m, 8600m), (2m, 12.345m)], 20m);

        Assert.Equal(8624.69m, net);   // 8600 + 24.69
        Assert.Equal(1724.94m, vat);
        Assert.Equal(10349.63m, total);
    }

    [Fact]
    public void Zero_vat_keeps_the_net()
    {
        var (net, vat, total) = InvoiceMath.Totals([(1m, 1500m)], 0m);

        Assert.Equal(0m, vat);
        Assert.Equal(net, total);
    }

    [Fact]
    public void Numbers_and_overdue()
    {
        Assert.Equal("2026-0007", InvoiceMath.Number(2026, 7));
        var today = new DateOnly(2026, 12, 7);
        Assert.True(InvoiceMath.Overdue(InvoiceStatus.Issued, today.AddDays(-1), today));
        Assert.False(InvoiceMath.Overdue(InvoiceStatus.Issued, today, today));
        Assert.False(InvoiceMath.Overdue(InvoiceStatus.Paid, today.AddDays(-30), today));
    }
}

/// <summary>Reports as Excel (W8).</summary>
public class ReportXlsxTests
{
    [Fact]
    public void The_workbook_opens_and_numbers_are_numbers()
    {
        var report = new ProMapCargo.Api.Services.Administration.ReportResult("Zarada po klijentu", DateTimeOffset.UtcNow.AddDays(-30), DateTimeOffset.UtcNow,
            ["Klijent", "Valuta", "Prihod"], [["Teklas", "EUR", "8.600,00"]]);

        var bytes = ProMapCargo.Api.Services.Administration.ReportQueries.Xlsx(report);

        using var document = DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Open(new MemoryStream(bytes), false);
        var cells = document.WorkbookPart!.WorksheetParts.Single().Worksheet!.Descendants<DocumentFormat.OpenXml.Spreadsheet.Cell>().ToList();
        var amount = cells.Single(c => c.DataType?.Value == DocumentFormat.OpenXml.Spreadsheet.CellValues.Number);
        Assert.Equal("8600.00", amount.CellValue!.Text);
    }
}
