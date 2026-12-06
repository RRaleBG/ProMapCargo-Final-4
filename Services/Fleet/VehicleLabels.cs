using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Fleet;

/// <summary>Serbian names of vehicle values, the same on every server-rendered page and export.</summary>
public static class VehicleLabels
{
    public static string Type(VehicleType type) => type switch
    {
        VehicleType.Truck => "Kamion",
        VehicleType.Tractor => "Tegljač",
        VehicleType.Trailer => "Prikolica",
        VehicleType.Van => "Lako teretno vozilo",
        VehicleType.Bus => "Autobus",
        VehicleType.Car => "Putničko vozilo",
        _ => "Specijalno vozilo",
    };

    public static string Type(string type) => Enum.TryParse<VehicleType>(type, out var value) ? Type(value) : type;

    /// <summary>Label and the CSS state used by the status chips on Vozila.</summary>
    public static (string Label, string Css) Status(VehicleStatus status) => status switch
    {
        VehicleStatus.Active => ("Aktivno", "active"),
        VehicleStatus.Maintenance => ("Servis", "maintenance"),
        VehicleStatus.OutOfService => ("Blokirano", "inactive"),
        _ => ("Neaktivno", "inactive"),
    };

    public static (string Label, string Css) Status(string status)
        => Enum.TryParse<VehicleStatus>(status, out var value) ? Status(value) : (status, "inactive");

    /// <summary>"Euro 6" from the stored "euro6"; null when not entered.</summary>
    public static string? Euro(string? emissionClass) => string.IsNullOrWhiteSpace(emissionClass)
        ? null
        : emissionClass.Trim().Replace("euro", "Euro ", StringComparison.OrdinalIgnoreCase).Replace("  ", " ");

    /// <summary>Document type of the compliance form ("registration") in Serbian.</summary>
    public static string Document(string? type) => type is not null && ComplianceQueries.DocumentTypes.TryGetValue(type, out var label)
        ? label
        : string.IsNullOrWhiteSpace(type) ? "Dokument" : type;

    public static string LogKind(VehicleLogKind kind) => kind switch
    {
        VehicleLogKind.ServiceMinor => "Mali servis",
        VehicleLogKind.ServiceMajor => "Veliki servis",
        VehicleLogKind.Repair => "Popravka",
        VehicleLogKind.Fault => "Prijavljena greška",
        _ => "Napomena",
    };

    public static string LogKind(string kind) => Enum.TryParse<VehicleLogKind>(kind, out var value) ? LogKind(value) : kind;

    /// <summary>Make, model or a name that is not just the registration (iTrack names vehicles by registration).</summary>
    public static string Describe(string registration, string? make, string? model, string? name, VehicleType type)
    {
        var makeModel = string.Join(" ", new[] { make, model }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Trim()));
        return makeModel.Length > 0 ? makeModel
            : !string.IsNullOrWhiteSpace(name) && !name.Trim().Equals(registration, StringComparison.OrdinalIgnoreCase) ? name.Trim()
            : Type(type);
    }
}
