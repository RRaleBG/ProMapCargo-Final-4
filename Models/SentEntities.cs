namespace ProMapCargo.Api.Models;

/// <summary>
/// The company's connection to the Polish SENT register (PUESC web service) and the carrier
/// data that every SENT supplement repeats. One row per company.
/// </summary>
public sealed class SentSettings
{
    public Guid CompanyId { get; set; }
    public Guid? TransporterProfileId { get; set; }

    /// <summary>The automation sends supplements by itself only when switched on.</summary>
    public bool Enabled { get; set; }

    /// <summary>PUESC test environment (te-ws.puesc.gov.pl) instead of production.</summary>
    public bool UseTestEnvironment { get; set; } = true;

    /// <summary>PUESC login of the company's (system) account.</summary>
    public string? Username { get; set; }

    /// <summary>PUESC password, encrypted with Data Protection (SentSecretProtector).</summary>
    public string? Password { get; set; }

    // Carrier (TraderInfo + TraderAddress of the SENT messages).
    public string? CarrierName { get; set; }

    /// <summary>Identifier type of the PDR 1324 glossary (e.g. VAT, NIP, INNY); asked by PUESC.</summary>
    public string? IdentityType { get; set; }
    public string? IdentityNumber { get; set; }
    public string? Street { get; set; }
    public string? HouseNumber { get; set; }
    public string? City { get; set; }
    public string? PostalCode { get; set; }
    public string? Country { get; set; }

    /// <summary>FailoverCarrierEmail: where SENT writes when the locator stops sending.</summary>
    public string? FailoverEmail { get; set; }

    /// <summary>Statements: the person who signs the supplement.</summary>
    public string? SignerFirstName { get; set; }
    public string? SignerLastName { get; set; }

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Which SENT message the carrier sends for an order.</summary>
public enum SentKind
{
    /// <summary>Goods into Poland: the Polish recipient registered (SENT_200), the carrier completes with SENT_202.</summary>
    Import,
    /// <summary>Goods out of / within Poland: the Polish sender registered (SENT_100), the carrier completes with SENT_102.</summary>
    Export,
}

public enum SentDeclarationStatus
{
    /// <summary>Waiting for the data the supplement needs (vehicle, locator, carrier settings...).</summary>
    NeedsData,
    /// <summary>Complete: the automation sends it on its next round.</summary>
    Ready,
    /// <summary>Accepted by PUESC, waiting for the SENT answer.</summary>
    Sent,
    /// <summary>SENT confirmed the supplement (SENT_211 / SENT_111).</summary>
    Confirmed,
    /// <summary>SENT refused it (SENT_500); the message says why.</summary>
    Rejected,
    /// <summary>PUESC could not be reached or refused the call; tried again later.</summary>
    Failed,
}

/// <summary>
/// One SENT notification the carrier has to complete for a transport order: the number and the
/// carrier key come from the Polish sender/recipient, the rest (vehicle, trailer, locator, dates,
/// border crossing) from the trip. The automation sends it, and sends it again when the vehicle
/// or the trailer of the trip changes.
/// </summary>
public sealed class SentDeclaration
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid TransportOrderId { get; set; }
    public SentKind Kind { get; set; }

    /// <summary>SENT number, e.g. SENT20260314000123.</summary>
    public string SentNumber { get; set; } = "";

    /// <summary>Carrier key (KD-…), encrypted with Data Protection.</summary>
    public string CarrierKey { get; set; } = "";

    /// <summary>GoodsTransportDocuments: type (e.g. CMR) and number.</summary>
    public string DocumentType { get; set; } = "CMR";
    public string? DocumentNumber { get; set; }

    /// <summary>Planned start and end of the carriage; empty: from the trip.</summary>
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }

    /// <summary>Border crossing into Poland (import) or out of it (export), e.g. "Kukuryki".</summary>
    public string? BorderPlace { get; set; }

    /// <summary>Optional road number at the crossing, e.g. "A2".</summary>
    public string? BorderRoad { get; set; }

    /// <summary>Driver key (DriverKey) when the Polish side gave one.</summary>
    public string? DriverKey { get; set; }

    public SentDeclarationStatus Status { get; set; } = SentDeclarationStatus.NeedsData;

    /// <summary>What is missing, what PUESC/SENT answered, in Serbian.</summary>
    public string? StatusMessage { get; set; }

    /// <summary>Hash of the data last sent: a change of vehicle, trailer or dates sends it again.</summary>
    public string? SentDataHash { get; set; }

    /// <summary>PUESC id of the last sent document (AcceptDocument), to fetch the SENT answer.</summary>
    public string? SysRef { get; set; }

    public string? LastResponseType { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? LastSentAt { get; set; }
    public DateTimeOffset? ConfirmedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
