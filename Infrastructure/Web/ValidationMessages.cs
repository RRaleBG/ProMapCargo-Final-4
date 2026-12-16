using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;

namespace ProMapCargo.Api.Infrastructure.Web;

/// <summary>
/// Serbian text for every validation rule without a message of its own (ASP.NET's defaults are
/// English and name the C# property). One place for all pages and controllers; the browser gets the
/// same texts through data-val-* (wwwroot/js/core/validation.js).
/// </summary>
public sealed class ValidationMessages : IValidationMetadataProvider
{
    /// <summary>A non-nullable property without [Required]. validation.js knows this text: it leaves such a field to the server.</summary>
    public const string Implicit = "Nedostaje vrednost.";

    public void CreateValidationMetadata(ValidationMetadataProviderContext context)
    {
        foreach (var rule in context.ValidationMetadata.ValidatorMetadata.OfType<ValidationAttribute>())
        {
            if (IsStandard(rule) && rule.ErrorMessageResourceName is null && Text(rule, context.Attributes.Contains(rule)) is { } text)
            {
                rule.ErrorMessage = text;
            }
        }
    }

    // [EmailAddress], [Url] and [Phone] carry their English text from the start, the others have none.
    private static bool IsStandard(ValidationAttribute rule) => rule.ErrorMessage is null || rule.ErrorMessage == rule switch
    {
        EmailAddressAttribute => new EmailAddressAttribute().ErrorMessage,
        UrlAttribute => new UrlAttribute().ErrorMessage,
        PhoneAttribute => new PhoneAttribute().ErrorMessage,
        _ => null,
    };

    private static string? Text(ValidationAttribute rule, bool declared) => rule switch
    {
        RequiredAttribute => declared ? "Obavezno polje." : Implicit,
        StringLengthAttribute { MinimumLength: 0 } => "Najviše {1} znakova.",
        StringLengthAttribute s when s.MinimumLength == s.MaximumLength => "Tačno {1} znakova.",
        StringLengthAttribute => "Od {2} do {1} znakova.",
        MaxLengthAttribute => "Najviše {1} znakova.",
        MinLengthAttribute => "Najmanje {1} znakova.",
        RangeAttribute => "Dozvoljeno je od {1} do {2}.",
        EmailAddressAttribute => "Unesite ispravnu e-adresu, npr. ime@firma.com.",
        CompareAttribute => "Vrednosti se ne poklapaju.",
        UrlAttribute => "Unesite celu adresu, npr. https://primer.rs.",
        PhoneAttribute => "Unesite ispravan broj telefona.",
        RegularExpressionAttribute => "Vrednost nije u ispravnom obliku.",
        _ => null,
    };

    /// <summary>Values that cannot be read at all (text in a number field, a broken date).</summary>
    public static void Configure(MvcOptions options)
    {
        options.ModelMetadataDetailsProviders.Add(new ValidationMessages());
        var messages = options.ModelBindingMessageProvider;
        messages.SetAttemptedValueIsInvalidAccessor((value, _) => $"Vrednost „{value}” nije ispravna.");
        messages.SetNonPropertyAttemptedValueIsInvalidAccessor(value => $"Vrednost „{value}” nije ispravna.");
        messages.SetValueIsInvalidAccessor(value => $"Vrednost „{value}” nije ispravna.");
        messages.SetUnknownValueIsInvalidAccessor(_ => "Vrednost nije ispravna.");
        messages.SetNonPropertyUnknownValueIsInvalidAccessor(() => "Vrednost nije ispravna.");
        messages.SetValueMustBeANumberAccessor(_ => "Unesite broj.");
        messages.SetNonPropertyValueMustBeANumberAccessor(() => "Unesite broj.");
        messages.SetValueMustNotBeNullAccessor(_ => Implicit);
        messages.SetMissingBindRequiredValueAccessor(_ => Implicit);
        messages.SetMissingKeyOrValueAccessor(() => Implicit);
        messages.SetMissingRequestBodyRequiredValueAccessor(() => "Nedostaju podaci zahteva.");
    }
}
