namespace ProMapCargo.Api.Models;

/// <summary>
/// The company's own toll rate for a country, in EUR per km of road in that country, optionally
/// only for vehicles with that many axles and that emission class (EU tolls are charged by both).
/// The trip calculation uses the most specific rate that fits the chosen vehicle.
/// </summary>
public sealed class TollRate
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }

    /// <summary>ISO 3166 alpha-2, upper case (RS, HU, AT...).</summary>
    public string CountryCode { get; set; } = "";

    /// <summary>Axles of the vehicle (2, 3, 4; 5 means 5 or more); null: every vehicle.</summary>
    public int? Axles { get; set; }

    /// <summary>Emission class as on the vehicle (e.g. "EURO 6"); null: every class.</summary>
    public string? EmissionClass { get; set; }

    public decimal EurPerKm { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
