using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Fonts;

namespace ProMapCargo.Api.Services.Rmpd;

/// <summary>
/// The RMPD confirmation as a PDF file: the same sections and wording as the PUESC sheet and as the
/// page /sent/rmpd/{id}/pdf, drawn on the server so it can be saved, mailed or sent to the driver
/// without the browser's print dialog.
/// </summary>
public static class RmpdPdf
{
    private const string Family = "Open Sans";
    private static readonly Color Line = new(220, 223, 225);
    private static readonly Color TitleFill = new(224, 228, 230);
    private static readonly Color SectionFill = new(235, 237, 238);
    private static readonly Color SubsectionFill = new(246, 246, 246);

    // PDFsharp finds no fonts on Linux (the VPS, Docker): ours are embedded in the assembly.
    static RmpdPdf() => GlobalFontSettings.FontResolver ??= new EmbeddedFonts();

    public static byte[] Render(RmpdDocument d)
    {
        var document = new Document();
        document.Info.Title = d.Number;
        document.Info.Subject = d.Official ? d.Message : "RMPD - carrier's own data";
        document.Info.Author = d.Carrier.Name ?? "";
        var normal = document.Styles[StyleNames.Normal]!;
        normal.Font.Name = Family;
        normal.Font.Size = 8;

        var page = document.AddSection();
        page.PageSetup = document.DefaultPageSetup.Clone();
        page.PageSetup.PageFormat = PageFormat.A4;
        page.PageSetup.LeftMargin = page.PageSetup.RightMargin = Unit.FromMillimeter(10);
        page.PageSetup.TopMargin = page.PageSetup.BottomMargin = Unit.FromMillimeter(10);

        var table = page.AddTable();
        table.Borders.Color = Line;
        table.Borders.Width = 0;
        table.AddColumn(Unit.FromMillimeter(95));
        table.AddColumn(Unit.FromMillimeter(95));

        Title(table, !d.Official ? "RMPD - CARRIER'S OWN DATA, NOT A CONFIRMATION ISSUED BY PUESC"
            : d.Message == "RMPD_110" ? "RMPD_110 - CONFIRMATION OF THE NOTIFICATION OF THE CARRIAGE AND ASSIGNING THE NUMBER"
            : $"{d.Message} - VIEW OF THE NOTIFICATION OF THE CARRIAGE", TitleFill, bold: true);

        var number = table.AddRow();
        Big(number.Cells[0], "", d.Number + (d.Status.Length > 0 ? " - " + d.Status : ""));
        if (d.CarrierKey is not null)
        {
            Big(number.Cells[1], "CARRIER KEY: ", d.CarrierKey);
        }

        if (d.Report is { } r)
        {
            Title(table, "REPORT INFORMATION", SectionFill);
            Pair(table,
                [("Date of registration", r.Registered), ("User registering the notification", r.Creator), ("Modification date", r.Modified), ("User modifying the notification", r.Modifier)],
                [("Checksum of source document", r.Checksum), ("Notification status", d.Status)]);
        }

        Trader(table, "CARRIER", d.Carrier);
        Trader(table, "SENDER", d.Sender);
        Trader(table, "RECIPIENT", d.Recipient);

        Title(table, "INFORMATION ON THE TRANSPORT OF GOODS", SectionFill);
        Pair(table,
            [
                ("Start date of the carriage of goods", d.StartDate), ("End date of the carriage of goods", d.EndDate),
                ("Information on the load country", d.CountryLoad), ("Information on the unload country", d.CountryUnload),
                ("Information about transported goods", d.Loaded ? "With goods" : "Without goods"),
                ("Transport document type", d.DocumentType), ("Transport document number", d.DocumentNumber),
            ],
            [
                ("Type of transport performed", d.TransportType),
                ("Selecting the type of permit or exemption from the obligation to have a permit", d.PermitType),
                ("Basis for exemption from the obligation to have a permit", d.NotObligedLegalBase),
                ("Previous RMPD number", d.PreviousNumber), ("Journey direction", d.JourneyDirection),
            ]);

        if (d.PermitInfo is { } permit)
        {
            Title(table, "PERMISSION INFO", SectionFill);
            Pair(table, [("Permission Number", permit.Number), ("Permission Country", permit.Country)],
                [("Valid from", permit.ValidFrom), ("Valid to", permit.ValidTo)]);
        }

        Title(table, "PLACE OF START AND END OF THE JOURNEY", SectionFill);
        Crossing(table, "Place of entry to Poland", d.Entry);
        Place(table, "Place of start of the journey", d.Start);
        Crossing(table, "Place of exit from Poland", d.Exit);
        Place(table, "Place of end of the journey", d.End);

        Title(table, "INFORMATION ON THE MEANS OF TRANSPORT", SectionFill);
        Pair(table,
            [
                ("Vehicle country", d.TruckCountry), ("Vehicle registration number", d.TruckNumber),
                ("Trailer country", d.TrailerCountry), ("Trailer registration number", d.TrailerNumber),
            ],
            [("GPS locator number", d.Locator), ("Backup GPS locator number", d.FailoverLocator)]);

        if (!string.IsNullOrWhiteSpace(d.Comments))
        {
            Title(table, "COMMENTS", SectionFill);
            Wide(table, d.Comments, bold: false);
        }

        if (!d.Official)
        {
            Wide(table, "Data entered by the carrier in ProMap Cargo. The official confirmation is the RMPD_110 document on puesc.gov.pl.", bold: true);
        }

        table.SetEdge(0, 0, 2, table.Rows.Count, Edge.Box, BorderStyle.Single, 1, Line);

        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();
        using var stream = new MemoryStream();
        renderer.PdfDocument.Save(stream, false);
        return stream.ToArray();
    }

    private static void Trader(Table table, string title, RmpdDocument.Party? p)
    {
        if (p is null)
        {
            return;
        }

        Title(table, "INFORMATION ON THE " + title, SectionFill);
        var row = Pair(table,
            [("idSISC identification number", p.IdSisc), ("Full name", p.Name), ("Identification type", p.IdentityType), ("Identification number", p.IdentityNumber)], []);
        row.Cells[1].AddParagraph("Address:").Format.Font.Underline = Underline.Single;
        Bold(row.Cells[1], p.Address);
        Bold(row.Cells[1], p.City);
    }

    private static void Crossing(Table table, string title, RmpdDocument.Border? b)
    {
        if (b is null)
        {
            return;
        }

        Title(table, title, SubsectionFill);
        Pair(table, [("Place of border crossing", b.Place), ("Province", b.Province)], [("Route number", b.Road), ("Latitude and Longitude", b.Position)]);
    }

    private static void Place(Table table, string title, RmpdDocument.Place? p)
    {
        if (p is null)
        {
            return;
        }

        Title(table, title, SubsectionFill);
        var row = Pair(table, [], [("Identifier of territorial division", p.Terc), ("Latitude and Longitude", p.Position)]);
        Bold(row.Cells[0], p.Address);
        Bold(row.Cells[0], p.City);
        Add(row.Cells[0], "Province", p.Province);
    }

    private static void Title(Table table, string text, Color fill, bool bold = false)
    {
        var row = table.AddRow();
        row.Cells[0].MergeRight = 1;
        row.Shading.Color = fill;
        row.Borders.Top.Width = row.Borders.Bottom.Width = 0.5;
        row.TopPadding = row.BottomPadding = Unit.FromPoint(2);
        // A heading never stays alone at the bottom of a page.
        row.KeepWith = 1;
        row.Cells[0].AddParagraph(text).Format.Font.Bold = bold;
    }

    private static Row Pair(Table table, (string Label, string? Value)[] left, (string Label, string? Value)[] right)
    {
        var row = table.AddRow();
        row.TopPadding = row.BottomPadding = Unit.FromPoint(3);
        foreach (var (label, value) in left)
        {
            Add(row.Cells[0], label, value);
        }

        foreach (var (label, value) in right)
        {
            Add(row.Cells[1], label, value);
        }

        return row;
    }

    /// <summary>"Label: value"; an empty value has no line, as on the PUESC sheet.</summary>
    private static void Add(Cell cell, string label, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        var paragraph = cell.AddParagraph(label + ": ");
        paragraph.AddFormattedText(value, TextFormat.Bold);
    }

    private static void Bold(Cell cell, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            cell.AddParagraph().AddFormattedText(value, TextFormat.Bold);
        }
    }

    private static void Big(Cell cell, string label, string value)
    {
        var paragraph = cell.AddParagraph(label);
        paragraph.AddFormattedText(value, TextFormat.Bold).Font.Size = 12;
        cell.VerticalAlignment = VerticalAlignment.Center;
        cell.Row!.TopPadding = cell.Row.BottomPadding = Unit.FromPoint(3);
    }

    private static void Wide(Table table, string text, bool bold)
    {
        var row = table.AddRow();
        row.Cells[0].MergeRight = 1;
        row.Borders.Top.Width = 0.5;
        row.TopPadding = row.BottomPadding = Unit.FromPoint(3);
        row.Cells[0].AddParagraph(text).Format.Font.Bold = bold;
    }

    private sealed class EmbeddedFonts : IFontResolver
    {
        // Every other family (MigraDoc's own fallbacks too) gets Open Sans: there is no system font to find.
        public FontResolverInfo ResolveTypeface(string familyName, bool bold, bool italic) => new(bold ? "OpenSans-Semibold" : "OpenSans-Regular", false, italic);

        public byte[] GetFont(string faceName)
        {
            using var stream = typeof(RmpdPdf).Assembly.GetManifestResourceStream($"rmpd-fonts/{faceName}.ttf")
                ?? throw new InvalidOperationException($"Font {faceName} is not embedded.");
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }
    }
}
