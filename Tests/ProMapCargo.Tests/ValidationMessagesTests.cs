using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ProMapCargo.Api.Infrastructure.Web;

namespace ProMapCargo.Tests;

/// <summary>Rules without a message of their own answer in Serbian, a message written on the rule stays.</summary>
public class ValidationMessagesTests
{
    private sealed class Form
    {
        [Required] public string? Declared { get; set; }
        [Required(ErrorMessage = "Unesite SENT broj.")] public string? Own { get; set; }
        public string Implicit { get; set; } = "";
        [StringLength(9)] public string? Max { get; set; }
        [StringLength(32, MinimumLength = 2)] public string? Between { get; set; }
        [Range(0, 60)] public int Tons { get; set; }
        [EmailAddress] public string? Email { get; set; }
    }

    [Theory]
    [InlineData(nameof(Form.Declared), "Obavezno polje.")]
    [InlineData(nameof(Form.Own), "Unesite SENT broj.")]
    [InlineData(nameof(Form.Implicit), ValidationMessages.Implicit)]
    [InlineData(nameof(Form.Max), "Najviše 9 znakova.")]
    [InlineData(nameof(Form.Between), "Od 2 do 32 znakova.")]
    [InlineData(nameof(Form.Tons), "Dozvoljeno je od 0 do 60.")]
    [InlineData(nameof(Form.Email), "Unesite ispravnu e-adresu, npr. ime@firma.com.")]
    public void Message(string property, string expected)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddControllers();
        services.Configure<MvcOptions>(ValidationMessages.Configure);
        using var provider = services.BuildServiceProvider();
        var metadata = provider.GetRequiredService<IModelMetadataProvider>().GetMetadataForProperty(typeof(Form), property);
        var rule = metadata.ValidatorMetadata.OfType<ValidationAttribute>().First(x => x is not DataTypeAttribute || x is EmailAddressAttribute);
        Assert.Equal(expected, rule.FormatErrorMessage(property));
    }
}
