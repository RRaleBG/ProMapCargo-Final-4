namespace ProMapCargo.Api.Services.Fleet;

/// <summary>The drivers page, built on the server: counters and one row per driver with everything shown.</summary>
public sealed record DriverBoard(DriverBoardKpi Kpi, IReadOnlyList<DriverRow> Rows);

public sealed record DriverBoardKpi(int Total, int Active, int OnTrip, int PhoneOnline, int Unavailable, int DocumentsDue);

/// <summary>
/// One driver. Two separate things that were mixed before: the work status (Aktivan, Na
/// odmoru, ...) set by the office, and the phone (online / last signal) from the driver's GPS.
/// </summary>
public sealed record DriverRow(
    Guid Id,
    string FullName,
    string Initials,
    string? EmployeeNumber,
    string? Phone,
    string? Email,
    string? Address,
    string? Notes,
    DateOnly? HireDate,
    bool LinkedToAccount,
    string Status,
    string StatusLabel,
    string StatusCss,
    string? LicenseNumber,
    string? LicenseCategories,
    Guid? VehicleId,
    string? Vehicle,
    string? VehicleDescription,
    Guid? TripId,
    string? TripNumber,
    string? TripState,
    string? TripRoute,
    // "online" (fix within 2 min), "stale" (within 15 min), "offline"; phone sends every 10-60 s.
    string PhoneState,
    string PhoneLabel,
    DateTimeOffset? LastGpsAt,
    string? CountryCode,
    IReadOnlyList<DriverDocument> Documents)
{
    /// <summary>The worst document state: "expired", "soon" (within 30 days), "missing" or "ok".</summary>
    public string DocumentsState => Documents.Any(x => x.State == "expired") ? "expired"
        : Documents.Any(x => x.State == "soon") ? "soon"
        : Documents.Any(x => x.State == "missing" && x.Required) ? "missing"
        : "ok";
}

/// <summary>A licence, certificate or vehicle document and how long it is valid.</summary>
public sealed record DriverDocument(string Name, string? Number, DateOnly? ValidUntil, bool Required, string State, string Label)
{
    public static DriverDocument Of(string name, string? number, DateOnly? validUntil, bool required, DateOnly today)
    {
        if (validUntil is not { } until)
        {
            return new DriverDocument(name, number, null, required, "missing", required ? "nije uneto" : "—");
        }

        var days = until.DayNumber - today.DayNumber;
        return days < 0
            ? new DriverDocument(name, number, until, required, "expired", $"isteklo {until:dd.MM.yyyy.}")
            : days <= 30
                ? new DriverDocument(name, number, until, required, "soon", $"ističe za {days} d ({until:dd.MM.yyyy.})")
                : new DriverDocument(name, number, until, required, "ok", $"do {until:dd.MM.yyyy.}");
    }
}