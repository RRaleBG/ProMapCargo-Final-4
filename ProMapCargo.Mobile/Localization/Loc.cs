using System.Text.Json;

namespace ProMapCargo.Mobile.Localization;

/// <summary>
/// App language (M8b): Serbian (the texts as written) or English (Resources/Raw/i18n/en.json,
/// Serbian text -> English). Chosen in Podešavanja · Jezik; applies after the app is opened again,
/// because the pages read their texts when they are created. A text without a translation stays
/// in Serbian, so a missing entry is never an empty label.
/// </summary>
public static class Loc
{
    private const string LanguageKey = "settings.language";
    private static Dictionary<string, string> english = new(StringComparer.Ordinal);

    public static string Language
    {
        get => Preferences.Default.Get(LanguageKey, "sr");
        set => Preferences.Default.Set(LanguageKey, value == "en" ? "en" : "sr");
    }

    public static bool IsEnglish { get; private set; }

    /// <summary>Loads the English texts once at start-up when English is chosen.</summary>
    public static void Initialize()
    {
        IsEnglish = Language == "en";
        if (!IsEnglish)
        {
            return;
        }

        try
        {
            using var stream = FileSystem.OpenAppPackageFileAsync("i18n/en.json").GetAwaiter().GetResult();
            english = JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? english;
        }
        catch (Exception)
        {
            IsEnglish = false; // no file: Serbian
        }
    }

    /// <summary>The text in the chosen language.</summary>
    public static string T(string serbian)
        => IsEnglish && english.TryGetValue(serbian, out var text) ? text : serbian;
}

/// <summary>XAML: <c>Text="{loc:T Text='Moja tura'}"</c>.</summary>
[ContentProperty(nameof(Text))]
[AcceptEmptyServiceProvider]
public sealed class TExtension : IMarkupExtension<string>
{
    public string Text { get; set; } = string.Empty;

    public string ProvideValue(IServiceProvider serviceProvider) => Loc.T(Text);

    object IMarkupExtension.ProvideValue(IServiceProvider serviceProvider) => ProvideValue(serviceProvider);
}
