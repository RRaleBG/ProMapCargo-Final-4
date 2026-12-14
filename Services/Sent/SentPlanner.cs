using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Sent;

/// <summary>What the automation does with a notification on this round.</summary>
public enum SentStep
{
    /// <summary>Nothing changed since SENT got it (or the order is over).</summary>
    Nothing,
    /// <summary>Data is missing: the declaration waits, the message says what.</summary>
    NeedsData,
    /// <summary>Send (first time, or again because the vehicle/trailer/dates changed).</summary>
    Send,
    /// <summary>Sent earlier: ask PUESC for SENT's answer.</summary>
    Poll,
}

public sealed record SentPlan(SentStep Step, SentSupplement? Supplement, string? Hash, IReadOnlyList<string> Missing);

/// <summary>
/// Fills a SENT notification from the order's trip (truck, trailer, locators, dates) and the
/// company's SENT settings, and decides what to do with it. Pure, so the rules are tested.
/// </summary>
public static class SentPlanner
{
    /// <summary>A failed send is retried after 5, 10, 15... minutes, at most every hour.</summary>
    public static TimeSpan RetryDelay(int attempts) => TimeSpan.FromMinutes(Math.Clamp(attempts, 1, 12) * 5);

    /// <summary>SENT answers within minutes; after two days without one the declaration is sent again.</summary>
    public static readonly TimeSpan AnswerTimeout = TimeSpan.FromDays(2);

    public static SentPlan Plan(
        SentDeclaration d,
        SentSettings? settings,
        string? carrierKey,
        TransportOrder order,
        Trip? trip,
        Vehicle? truck,
        Vehicle? trailer,
        DateTimeOffset now,
        TimeZoneInfo zone)
    {
        if (order.Status is TransportOrderStatus.Cancelled or TransportOrderStatus.Closed
            || trip?.Status == TripStatus.Cancelled)
        {
            return new SentPlan(SentStep.Nothing, null, null, []);
        }

        var missing = new List<string>();
        if (settings is null || !settings.Enabled)
        {
            missing.Add("SENT automatika nije uključena (SENT podešavanja)");
        }
        else
        {
            if (string.IsNullOrWhiteSpace(settings.Username) || string.IsNullOrWhiteSpace(settings.Password))
            {
                missing.Add("PUESC korisnik i lozinka");
            }

            if (Blank(settings.CarrierName, settings.IdentityType, settings.IdentityNumber, settings.Street,
                    settings.HouseNumber, settings.City, settings.PostalCode, settings.Country))
            {
                missing.Add("podaci prevoznika (naziv, identifikator, adresa)");
            }

            if (Blank(settings.SignerFirstName, settings.SignerLastName))
            {
                missing.Add("ime i prezime potpisnika izjave");
            }
        }

        if (!SentXmlBuilder.IsSentNumber(d.SentNumber))
        {
            missing.Add("ispravan SENT broj (SENT + 14 cifara)");
        }

        if (!SentXmlBuilder.IsCarrierKey(carrierKey))
        {
            missing.Add("ispravan ključ prevoznika (KD-…)");
        }

        if (string.IsNullOrWhiteSpace(d.DocumentNumber) || d.DocumentNumber.Trim().Length < 2)
        {
            missing.Add("broj prevoznog dokumenta (CMR)");
        }

        if (trip is null)
        {
            missing.Add("tura za nalog");
        }

        if (truck is null)
        {
            missing.Add("vozilo na turi");
        }
        else
        {
            if (SentXmlBuilder.Plate(truck.Registration).Length < 4)
            {
                missing.Add("registracija vozila");
            }

            if (!SentXmlBuilder.IsGeoLocator(truck.SentGeoLocatorNumber))
            {
                missing.Add($"broj SENT lokatora za vozilo {truck.Registration}");
            }

            if (!string.IsNullOrWhiteSpace(truck.SentFailoverLocatorNumber) && !SentXmlBuilder.IsFailoverLocator(truck.SentFailoverLocatorNumber))
            {
                missing.Add($"ispravan rezervni lokator za vozilo {truck.Registration}");
            }
        }

        var start = d.StartDate ?? Day(trip?.StartedAt ?? trip?.PlannedStartAt, zone);
        var end = d.EndDate ?? Day(trip?.PlannedArrivalAt, zone);
        if (start is null)
        {
            missing.Add("datum početka prevoza");
        }

        if (end is null)
        {
            missing.Add("planirani datum kraja prevoza");
        }
        else if (start is not null && end < start)
        {
            missing.Add("kraj prevoza pre početka");
        }

        if (d.Kind == SentKind.Import && string.IsNullOrWhiteSpace(d.BorderPlace))
        {
            missing.Add("granični prelaz ulaska u Poljsku");
        }

        if (!string.IsNullOrWhiteSpace(d.DriverKey) && !System.Text.RegularExpressions.Regex.IsMatch(d.DriverKey.Trim(), "^[a-zA-Z0-9@#%]{8,20}$"))
        {
            missing.Add("ispravan ključ vozača (8–20 znakova)");
        }

        if (missing.Count > 0)
        {
            return new SentPlan(SentStep.NeedsData, null, null, missing);
        }

        var supplement = new SentSupplement(
            d.Kind,
            d.SentNumber,
            carrierKey!,
            new SentCarrier(settings!.CarrierName!, settings.IdentityType!.Trim().ToUpperInvariant(), settings.IdentityNumber!.Trim(),
                settings.Street!, settings.HouseNumber!, settings.City!, settings.PostalCode!, settings.Country!),
            truck!.Registration,
            trailer?.Registration is { } t && SentXmlBuilder.Plate(t).Length >= 4 ? t : null,
            truck.SentGeoLocatorNumber,
            string.IsNullOrWhiteSpace(truck.SentFailoverLocatorNumber) ? null : truck.SentFailoverLocatorNumber,
            settings.FailoverEmail,
            d.DriverKey,
            d.DocumentType,
            d.DocumentNumber!,
            start!.Value,
            end!.Value,
            d.BorderPlace,
            d.BorderRoad,
            DocumentId(d.Id, d.Attempts + 1),
            settings.SignerFirstName!,
            settings.SignerLastName!);

        var hash = SentXmlBuilder.DataHash(supplement);

        // Goods delivered: SENT already has what it needs; nothing is sent after the end.
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var over = order.Status == TransportOrderStatus.Delivered || end < today.AddDays(-1);

        var step = d.Status switch
        {
            SentDeclarationStatus.Sent when hash != d.SentDataHash && !over => SentStep.Send,
            SentDeclarationStatus.Sent when d.LastSentAt is { } at && now - at > AnswerTimeout && !over => SentStep.Send,
            SentDeclarationStatus.Sent => SentStep.Poll,
            _ when over => SentStep.Nothing,
            SentDeclarationStatus.Confirmed or SentDeclarationStatus.Rejected when hash == d.SentDataHash => SentStep.Nothing,
            SentDeclarationStatus.Failed when hash == d.SentDataHash && d.LastSentAt is { } at && now - at < RetryDelay(d.Attempts) => SentStep.Nothing,
            _ => SentStep.Send,
        };

        return new SentPlan(step, supplement, hash, []);
    }

    /// <summary>DocumentId of the message: unique per declaration and attempt (2–70 characters).</summary>
    public static string DocumentId(Guid declarationId, int attempt) => $"PMC-{declarationId:N}-{attempt}";

    private static DateOnly? Day(DateTimeOffset? at, TimeZoneInfo zone)
        => at is { } a ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(a, zone).DateTime) : null;

    private static bool Blank(params string?[] values) => values.Any(string.IsNullOrWhiteSpace);
}
