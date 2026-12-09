using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Pages.Vehicles;

/// <summary>
/// /vehicles/new (and ?id= to change one): the vehicle form, posted to this page and saved by
/// IVehicleService (the same rules as PUT/POST api/business/vehicles). On a refusal the form
/// comes back with what was typed and the reason.
/// </summary>
public sealed class NewModel(IVehicleService vehicles) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public VehicleForm Form { get; set; } = new();

    public bool IsEdit => Id is not null;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Id is Guid id)
        {
            var vehicle = (await vehicles.VehiclesAsync(ct)).FirstOrDefault(x => x.Id == id);
            if (vehicle is null)
            {
                TempData["Toast.Error"] = "Vozilo nije pronađeno.";
                return RedirectToPage("/Vehicles/Index");
            }

            Form = VehicleForm.From(vehicle);
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        try
        {
            var input = Form.ToInput();
            var saved = Id is Guid id
                ? await vehicles.UpdateVehicleAsync(id, input, ct)
                : await vehicles.CreateVehicleAsync(input, ct);
            TempData["Toast.Success"] = $"Vozilo {saved.Registration} je sačuvano.";
            return Redirect($"/vehicles?vehicle={saved.Id}");
        }
        catch (Exception ex) when (ex is ValidationException or ConflictException or NotFoundException or PermissionDeniedException or FormatException)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            TempData["Toast.Error"] = ex.Message;
            return Page();
        }
    }
}

/// <summary>
/// The form's fields as typed (text), named like the inputs. Numbers are read with a dot or a
/// comma, whatever the server's culture; dates as yyyy-MM-dd from the date inputs.
/// </summary>
public sealed class VehicleForm
{
    public string? VehicleName { get; set; }
    public string? RegistrationNumber { get; set; }
    public string? FleetNumber { get; set; }
    public string? Vin { get; set; }
    public string? VehicleType { get; set; }
    public string? Manufacturer { get; set; }
    public string? Model { get; set; }
    public string? ProductionYear { get; set; }
    public string? RegistrationDate { get; set; }
    public string? RegistrationExpiry { get; set; }
    public string? RegistrationOffice { get; set; }
    public string? RegistrationDocument { get; set; }
    public string? Engine { get; set; }
    public string? EnginePower { get; set; }
    public string? EmissionClass { get; set; }
    public string? FuelType { get; set; }
    public string? GrossWeight { get; set; }
    public string? EmptyWeight { get; set; }
    public string? VehicleHeight { get; set; }
    public string? VehicleWidth { get; set; }
    public string? VehicleLength { get; set; }
    public string? AxleLoad { get; set; }
    public string? Axles { get; set; }
    public string? MaxSpeed { get; set; }
    public string? VehicleStatus { get; set; }
    public string? Department { get; set; }
    public string? PaymentCards { get; set; }
    public string? VehicleNotes { get; set;}
    public string? TechnicalInspection { get; set; }
    public string? TirExpiry { get; set; }
    public string? EuroConfirmation { get; set; }
    public string? TachographCalibration { get; set; }
    public string? ServiceIntervalKm { get; set; }
    public string? ServiceIntervalMonths { get; set; }

    public VehicleInput ToInput() => new()
    {
        Name = Text(VehicleName),
        Registration = Text(RegistrationNumber)?.ToUpperInvariant(),
        FleetNumber = Text(FleetNumber),
        Vin = Text(Vin)?.ToUpperInvariant(),
        Type = Enum<VehicleType>(VehicleType, "tip vozila"),
        Make = Text(Manufacturer),
        Model = Text(Model),
        Year = Int(ProductionYear, "godina proizvodnje"),
        RegistrationDate = Date(RegistrationDate, "datum registracije"),
        RegistrationExpiry = Date(RegistrationExpiry, "registracija važi do"),
        RegistrationOffice = Text(RegistrationOffice),
        RegistrationDocument = Text(RegistrationDocument),
        Engine = Text(Engine),
        EnginePowerKw = Int(EnginePower, "snaga motora"),
        EmissionClass = Text(EmissionClass),
        Fuel = Enum<FuelType>(FuelType, "gorivo"),
        GrossWeightTons = Number(GrossWeight, "ukupna masa"),
        EmptyWeightTons = Number(EmptyWeight, "masa praznog vozila"),
        HeightMeters = Number(VehicleHeight, "visina"),
        WidthMeters = Number(VehicleWidth, "širina"),
        LengthMeters = Number(VehicleLength, "dužina"),
        AxleLoadTons = Number(AxleLoad, "osovinsko opterećenje"),
        Axles = Int(Axles, "broj osovina"),
        MaxSpeedKmh = Number(MaxSpeed, "najveća brzina"),
        Status = Enum<VehicleStatus>(VehicleStatus, "status"),
        Department = Text(Department),
        PaymentCards = (PaymentCards ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
        Notes = Text(VehicleNotes),
        TechnicalInspectionExpiry = Date(TechnicalInspection, "tehnički pregled"),
        TirExpiry = Date(TirExpiry, "TIR"),
        EuroConfirmationExpiry = Date(EuroConfirmation, "Euro potvrda"),
        TachographCalibrationExpiry = Date(TachographCalibration, "baždarenje tahografa"),
        ServiceIntervalKm = Int(ServiceIntervalKm?.Replace(".", "").Replace(" ", ""), "servis na svakih (km)"),
        ServiceIntervalMonths = Int(ServiceIntervalMonths, "servis na svakih (meseci)"),
    };

    public static VehicleForm From(Vehicle v) => new()
    {
        VehicleName = v.Name,
        RegistrationNumber = v.Registration,
        FleetNumber = v.FleetNumber,
        Vin = v.VIN,
        VehicleType = v.Type.ToString(),
        Manufacturer = v.Make,
        Model = v.Model,
        ProductionYear = v.Year?.ToString(CultureInfo.InvariantCulture),
        RegistrationDate = Iso(v.RegistrationDate),
        RegistrationExpiry = Iso(v.RegistrationExpiry),
        RegistrationOffice = v.RegistrationOffice,
        RegistrationDocument = v.RegistrationDocument,
        Engine = v.Engine,
        EnginePower = v.EnginePowerKw?.ToString(CultureInfo.InvariantCulture),
        EmissionClass = v.EmissionClass,
        FuelType = v.Fuel.ToString(),
        GrossWeight = Invariant(v.GrossWeightTons),
        EmptyWeight = Invariant(v.EmptyWeightTons),
        VehicleHeight = Invariant(v.HeightMeters),
        VehicleWidth = Invariant(v.WidthMeters),
        VehicleLength = Invariant(v.LengthMeters),
        AxleLoad = Invariant(v.AxleLoadTons),
        Axles = v.Axles.ToString(CultureInfo.InvariantCulture),
        MaxSpeed = Invariant(v.MaxSpeedKmh),
        VehicleStatus = v.Status.ToString(),
        Department = v.Department,
        PaymentCards = string.Join(Environment.NewLine, v.PaymentCards.Count > 0 ? v.PaymentCards : v.FuelCard is { Length: > 0 } legacy ? [legacy] : []),
        VehicleNotes = v.Notes,
        TechnicalInspection = Iso(v.TechnicalInspectionExpiry),
        TirExpiry = Iso(v.TirExpiry),
        EuroConfirmation = Iso(v.EuroConfirmationExpiry),
        TachographCalibration = Iso(v.TachographCalibrationExpiry),
        ServiceIntervalKm = v.ServiceIntervalKm?.ToString(CultureInfo.InvariantCulture),
        ServiceIntervalMonths = v.ServiceIntervalMonths?.ToString(CultureInfo.InvariantCulture),
    };

    // ---- Reading what was typed ----

    internal static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    internal static decimal? Number(string? value, string label)
    {
        if (Text(value) is not { } text) return null;
        return decimal.TryParse(text.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var number)
            ? number
            : throw new FormatException($"Polje „{label}“ mora biti broj.");
    }

    internal static int? Int(string? value, string label)
    {
        if (Text(value) is not { } text) return null;
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
            ? number
            : throw new FormatException($"Polje „{label}“ mora biti ceo broj.");
    }

    internal static DateOnly? Date(string? value, string label)
    {
        if (Text(value) is not { } text) return null;
        return DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : throw new FormatException($"Polje „{label}“ nije ispravan datum.");
    }

    internal static T? Enum<T>(string? value, string label) where T : struct, System.Enum
    {
        if (Text(value) is not { } text) return null;
        return System.Enum.TryParse<T>(text, ignoreCase: true, out var parsed) && System.Enum.IsDefined(parsed)
            ? parsed
            : throw new FormatException($"Polje „{label}“ ima nepoznatu vrednost.");
    }

    internal static string? Iso(DateOnly? value) => value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static string? Invariant(decimal? value) => value?.ToString("0.###", CultureInfo.InvariantCulture);
}
