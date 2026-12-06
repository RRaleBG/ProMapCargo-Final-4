namespace ProMapCargo.Api.Infrastructure.Web;

/// <summary>
/// One title per page: ViewData["Title"] holds what the page is ("PŽ 047-BV · Detalji vozila"),
/// ViewData["Section"] the menu group above it ("Fleet · Vozila"). The layout adds the product
/// name for the browser tab, so pages never repeat it.
/// </summary>
public static class PageTitles
{
    public const string Product = "ProMap Cargo";

    /// <summary>The heading shown on the page and in the breadcrumb, without the product name.</summary>
    public static string Heading(object? title)
    {
        var text = title?.ToString()?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return Product;
        }

        foreach (var affix in new[] { " · " + Product, Product + " · " })
        {
            text = text.Replace(affix, string.Empty, StringComparison.Ordinal);
        }

        return string.IsNullOrWhiteSpace(text) ? Product : text.Trim();
    }

    /// <summary>The browser tab: "Vozila · ProMap Cargo".</summary>
    public static string Document(object? title)
    {
        var heading = Heading(title);
        return heading == Product ? Product : $"{heading} · {Product}";
    }
}
