namespace ProMapCargo.Api.Models;

/// <summary>TypeOfRoadTransport of RMPD_100.</summary>
public enum RmpdTransportType
{
    /// <summary>Between Poland and the carrier's own country (Serbia - Poland).</summary>
    Bilateral,
    /// <summary>Through Poland, neither loading nor unloading in Poland.</summary>
    Transit,
    /// <summary>Between Poland and a third country (not the carrier's).</summary>
    ThirdCountry,
    /// <summary>Loading and unloading in Poland.</summary>
    Cabotage,
}

/// <summary>TypeOfPermission of RMPD_100: the permit used, or no permit needed.</summary>
public enum RmpdPermitType
{
    /// <summary>Bilateral road permit (ROAD_PERMISSION).</summary>
    RoadPermission,
    /// <summary>ECMT / CEMT permit (EKMT_PERMISSION).</summary>
    EkmtPermission,
    /// <summary>Cabotage permit (CABOTAGE).</summary>
    Cabotage,
    /// <summary>No permit needed (NOT_OBLIGED); the legal basis is then required.</summary>
    NotObliged,
}

public enum RmpdDeclarationStatus
{
    /// <summary>Data is missing; the message says what.</summary>
    NeedsData,
    /// <summary>Complete; sent on the next round (at most 9 days before the start).</summary>
    Ready,
    /// <summary>Accepted by PUESC, waiting for the RMPD answer.</summary>
    Sent,
    /// <summary>RMPD gave the number (RMPD_110 / RMPD_111), or it was entered by hand.</summary>
    Registered,
    /// <summary>RMPD refused it (RMPD_500 with errors).</summary>
    Rejected,
    /// <summary>PUESC could not be reached or refused the call; tried again later.</summary>
    Failed,
    /// <summary>Cancelled in RMPD (RMPD_104) or by hand.</summary>
    Cancelled,
    /// <summary>The carriage is over.</summary>
    Completed,
}

/// <summary>
/// A transport permit of the company (bilateral, ECMT, cabotage). The RMPD notification names the
/// permit the carriage is done under; the register saves typing the number on every notification.
/// </summary>
public sealed class TransportPermit
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public RmpdPermitType Type { get; set; } = RmpdPermitType.RoadPermission;
    /// <summary>PermissionNumber, e.g. 9289444.</summary>
    public string Number { get; set; } = "";
    /// <summary>PermissionCountry: two letters; RS on the confirmations Serbian carriers get.</summary>
    public string Country { get; set; } = "RS";
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
    /// <summary>Single-journey permit: used once out and once back (the return names the first RMPD number).</summary>
    public bool SingleUse { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Sender or recipient of the goods (TraderOrPersonIDNull).</summary>
public sealed class RmpdParty
{
    public string? Name { get; set; }
    /// <summary>PDR 1324: NIP, VAT UE, INNY, BRAK...</summary>
    public string? IdentityType { get; set; }
    public string? IdentityNumber { get; set; }
    public string? Street { get; set; }
    public string? HouseNumber { get; set; }
    public string? City { get; set; }
    public string? PostalCode { get; set; }
    public string? Country { get; set; }
}

/// <summary>Place of entry to or exit from Poland (BorderCross).</summary>
public sealed class RmpdBorder
{
    /// <summary>Border crossing name.</summary>
    public string? Place { get; set; }
    /// <summary>Road at the crossing (e.g. DK19, A2).</summary>
    public string? Road { get; set; }
    /// <summary>Voivodeship TERC code (02...32).</summary>
    public string? Province { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
}

/// <summary>Start or end of the journey inside Poland (GeoAddressPL).</summary>
public sealed class RmpdPlace
{
    public string? Street { get; set; }
    public string? HouseNumber { get; set; }
    public string? City { get; set; }
    public string? PostalCode { get; set; }
    /// <summary>Voivodeship TERC code (02...32).</summary>
    public string? Province { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
}

/// <summary>
/// The carrier's own RMPD notification of a carriage through Poland (RMPD_100), tied to a
/// transport order and its trip: the truck, trailer, locator and dates come from the trip, the
/// parties and places from the order's stops. PUESC answers with the RMPD number and the carrier
/// key (RMPD_110); a later change of truck, trailer or dates is sent as an update (RMPD_101).
/// </summary>
public sealed class RmpdDeclaration
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid TransportOrderId { get; set; }
    public RmpdDeclarationStatus Status { get; set; } = RmpdDeclarationStatus.NeedsData;
    /// <summary>What is missing, what PUESC/RMPD answered, in Serbian.</summary>
    public string? StatusMessage { get; set; }
    /// <summary>Opened by the system (Poland on the order's route) rather than by a dispatcher.</summary>
    public bool CreatedAutomatically { get; set; }

    /// <summary>RMPD number, e.g. RMPD20260930002004.</summary>
    public string? RmpdNumber { get; set; }
    /// <summary>Carrier key (KD-…) from RMPD_110, encrypted with Data Protection.</summary>
    public string? CarrierKey { get; set; }
    /// <summary>
    /// The last RMPD_110/RMPD_111 as received, encrypted like the key it carries: the confirmation
    /// document (PDF) is drawn from it. Null for a number entered by hand.
    /// </summary>
    public string? ConfirmationXml { get; set; }
    /// <summary>Status RMPD reported (e.g. COMPLETE).</summary>
    public string? RemoteStatus { get; set; }

    public RmpdTransportType TransportType { get; set; } = RmpdTransportType.Bilateral;
    public RmpdPermitType PermitType { get; set; } = RmpdPermitType.RoadPermission;
    public Guid? PermitId { get; set; }
    /// <summary>NotObligedLegalBase (PDR 2147) when no permit is needed.</summary>
    public string? NotObligedLegalBase { get; set; }
    /// <summary>JourneyDirection: 1 outward, 2 return on the same permit (needs the earlier RMPD number).</summary>
    public int JourneyDirection { get; set; } = 1;
    public string? PreviousRmpdNumber { get; set; }

    /// <summary>With goods; an empty run sends no sender, recipient or documents.</summary>
    public bool Loaded { get; set; } = true;
    public string? CountryLoad { get; set; }
    public string? CountryUnload { get; set; }
    public string DocumentType { get; set; } = "CMR";
    public string? DocumentNumber { get; set; }
    /// <summary>Start and planned end of the carriage; empty: from the trip.</summary>
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }

    public RmpdParty Sender { get; set; } = new();
    public RmpdParty Recipient { get; set; } = new();
    public RmpdBorder Entry { get; set; } = new();
    public RmpdBorder Exit { get; set; } = new();
    public RmpdPlace StartInPoland { get; set; } = new();
    public RmpdPlace EndInPoland { get; set; } = new();

    /// <summary>Registration country of the truck and the trailer; empty: the carrier's country.</summary>
    public string? TruckCountry { get; set; }
    public string? TrailerCountry { get; set; }
    public string? Comments { get; set; }

    /// <summary>Hash of the data last sent: a change sends the update (RMPD_101).</summary>
    public string? SentDataHash { get; set; }
    /// <summary>PUESC id of the last sent document, to fetch the RMPD answer.</summary>
    public string? SysRef { get; set; }
    public string? LastResponseType { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? LastSentAt { get; set; }
    public DateTimeOffset? RegisteredAt { get; set; }
    /// <summary>When the "no RMPD number near the border" alert was raised (once per notification).</summary>
    public DateTimeOffset? BorderAlertAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
