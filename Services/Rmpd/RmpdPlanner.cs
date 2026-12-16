using System.Text.RegularExpressions;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Sent;

namespace ProMapCargo.Api.Services.Rmpd;

/// <summary>What the automation does with an RMPD notification on this round.</summary>
public enum RmpdStep
{
    /// <summary>Nothing to send (registered and unchanged, cancelled, over).</summary>
    Nothing,
    /// <summary>Data is missing: the message says what.</summary>
    NeedsData,
    /// <summary>Complete, but more than 9 days before the start (R06): sent later.</summary>
    Wait,
    /// <summary>Register it (RMPD_100).</summary>
    Register,
    /// <summary>Registered, but the trip changed (truck, trailer, dates...): send the update (RMPD_101).</summary>
    Update,
    /// <summary>Sent earlier: ask PUESC for the RMPD answer.</summary>
    Poll,
    /// <summary>The carriage is over: the notification is closed here.</summary>
    Complete,
}

public sealed record RmpdPlan(RmpdStep Step, RmpdNotification? Notification, string? Hash, IReadOnlyList<string> Missing, string? Note = null);

/// <summary>
/// Fills an RMPD notification from its order's trip (truck, trailer, locator, dates), the company's
/// PUESC/carrier settings and the chosen permit, checks it against the RMPD rules (R03-R21 of the
/// technical specification) and decides what to do. Pure, so the rules are tested.
/// </summary>
public static partial class RmpdPlanner
{
    /// <summary>Hash stored for a notification registered by hand on the PUESC portal: never updated by itself.</summary>
    public const string ManualHash = "manual";

    /// <summary>RMPD accepts the start at most 9 days ahead (R06).</summary>
    public const int DaysAhead = 9;

    public static RmpdPlan Plan(
        RmpdDeclaration d,
        SentSettings? settings,
        string? carrierKey,
        TransportOrder order,
        Trip? trip,
        Vehicle? truck,
        Vehicle? trailer,
        TransportPermit? permit,
        DateTimeOffset now,
        TimeZoneInfo zone)
    {
        if (d.Status is RmpdDeclarationStatus.Cancelled or RmpdDeclarationStatus.Completed
            || order.Status is TransportOrderStatus.Cancelled
            || trip?.Status == TripStatus.Cancelled)
        {
            return new RmpdPlan(RmpdStep.Nothing, null, null, []);
        }

        if (d.Status == RmpdDeclarationStatus.Sent)
        {
            // Already at PUESC: whatever changed meanwhile waits for the answer. A second RMPD_100
            // would register the same carriage twice, so it is never sent again by itself.
            return new RmpdPlan(RmpdStep.Poll, null, null, []);
        }

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var plannedStart = d.StartDate ?? Day(trip?.StartedAt ?? trip?.PlannedStartAt, zone);
        var end = d.EndDate ?? Day(trip?.PlannedArrivalAt, zone);
        var over = order.Status is TransportOrderStatus.Delivered or TransportOrderStatus.Closed || end is { } e0 && e0 < today.AddDays(-1);
        if (over)
        {
            return new RmpdPlan(d.Status == RmpdDeclarationStatus.Registered ? RmpdStep.Complete : RmpdStep.Nothing, null, null, []);
        }

        var automatic = settings is { Enabled: true };
        if (d.Status == RmpdDeclarationStatus.Registered && (!automatic || d.SentDataHash == ManualHash))
        {
            // Registered on the portal (or with the automation off): the dispatcher keeps it up to date there.
            return new RmpdPlan(RmpdStep.Nothing, null, null, []);
        }

        var missing = new List<string>();
        if (!automatic)
        {
            missing.Add("automatsko slanje nije uključeno (PUESC nalog i prevoznik)");
        }

        if (settings is not null)
        {
            if (automatic && (string.IsNullOrWhiteSpace(settings.Username) || string.IsNullOrWhiteSpace(settings.Password)))
            {
                missing.Add("PUESC korisnik i lozinka");
            }

            if (Blank(settings.CarrierName, settings.IdentityType, settings.IdentityNumber, settings.Street, settings.HouseNumber,
                    settings.City, settings.PostalCode, settings.Country))
            {
                missing.Add("podaci prevoznika (naziv, identifikator, adresa)");
            }

            if (Blank(settings.SignerFirstName, settings.SignerLastName))
            {
                missing.Add("ime i prezime potpisnika izjave");
            }
        }
        else
        {
            missing.Add("podaci prevoznika (PUESC nalog i prevoznik)");
        }

        var load = Country(d.CountryLoad);
        var unload = Country(d.CountryUnload);
        if (load is null)
        {
            missing.Add("država utovara");
        }

        if (unload is null)
        {
            missing.Add("država istovara");
        }

        if (d.Loaded)
        {
            CheckParty(d.Sender, "pošiljalac", missing);
            CheckParty(d.Recipient, "primalac", missing);
            if (string.IsNullOrWhiteSpace(d.DocumentType) || string.IsNullOrWhiteSpace(d.DocumentNumber) || d.DocumentNumber.Trim().Length < 2)
            {
                missing.Add("prevozni dokument (vrsta i broj CMR-a)");
            }
        }

        RmpdPermit? header = null;
        if (d.PermitType == RmpdPermitType.NotObliged)
        {
            if (string.IsNullOrWhiteSpace(d.NotObligedLegalBase) || d.NotObligedLegalBase.Trim().Length < 2)
            {
                missing.Add("pravni osnov oslobođenja od dozvole");
            }
        }
        else if (permit is null)
        {
            missing.Add("dozvola (izaberite iz registra dozvola)");
        }
        else
        {
            if (Country(permit.Country) is null || string.IsNullOrWhiteSpace(permit.Number))
            {
                missing.Add("broj i država dozvole");
            }
            else
            {
                header = new RmpdPermit(permit.Country.Trim().ToUpperInvariant(), permit.ValidFrom, permit.ValidTo, permit.Number.Trim());
            }

            if (plannedStart is { } ps && (permit.ValidFrom > ps || permit.ValidTo is { } vt && vt < ps))
            {
                missing.Add($"dozvola {permit.Number} ne važi na dan početka prevoza");
            }
        }

        if (d.JourneyDirection == 2 && !RmpdXmlBuilder.IsRmpdNumber(d.PreviousRmpdNumber))
        {
            missing.Add("RMPD broj odlaznog prevoza (povratak po istoj dozvoli)");
        }

        // R17/R18 and R20/R21: loading in Poland needs the start place there, otherwise the entry crossing.
        var startIn = load == "PL" ? CheckPlace(d.StartInPoland, "mesto početka u Poljskoj", missing) : null;
        var entry = load is not null && load != "PL" ? CheckBorder(d.Entry, "granični prelaz ulaska u Poljsku", missing) : null;
        var endIn = unload == "PL" ? CheckPlace(d.EndInPoland, "mesto završetka u Poljskoj", missing) : null;
        var exit = unload is not null && unload != "PL" ? CheckBorder(d.Exit, "granični prelaz izlaska iz Poljske", missing) : null;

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
            if (RmpdXmlBuilder.Plate(truck.Registration).Length < 4)
            {
                missing.Add("registracija vozila");
            }

            // RMPD takes Z, U and M locators only (no A, which SENT allows).
            if (!IsLocator(truck.SentGeoLocatorNumber))
            {
                missing.Add($"broj GPS lokatora (SENT-GEO) za vozilo {truck.Registration}");
            }
            else if (!string.IsNullOrWhiteSpace(truck.SentFailoverLocatorNumber) && !IsLocator(truck.SentFailoverLocatorNumber))
            {
                missing.Add($"ispravan rezervni lokator za vozilo {truck.Registration}");
            }
            else if (string.Equals(truck.SentGeoLocatorNumber?.Trim(), truck.SentFailoverLocatorNumber?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                missing.Add("rezervni lokator mora biti različit od glavnog");
            }
        }

        var carrierCountry = Country(settings?.Country);
        var truckCountry = Country(d.TruckCountry) ?? carrierCountry;
        if (truckCountry is null)
        {
            missing.Add("država registracije vozila");
        }

        if (plannedStart is null)
        {
            missing.Add("datum početka prevoza");
        }

        if (end is null)
        {
            missing.Add("planirani datum kraja prevoza");
        }
        else if (plannedStart is not null && end < plannedStart)
        {
            missing.Add("kraj prevoza pre početka");
        }

        var updating = RmpdXmlBuilder.IsRmpdNumber(d.RmpdNumber);
        if (updating && !SentXmlBuilder.IsCarrierKey(carrierKey))
        {
            missing.Add("ključ prevoznika (KD-…) iz potvrde, za slanje izmene");
        }

        if (missing.Count > 0)
        {
            return new RmpdPlan(RmpdStep.NeedsData, null, null, missing);
        }

        // R06: a registration may not start before today. R15: an update not before the day it was registered.
        var floor = updating && d.RegisteredAt is { } reg ? Day(reg, zone)!.Value : today;
        var start = Max(plannedStart!.Value, floor);
        if (end!.Value < start)
        {
            return new RmpdPlan(RmpdStep.NeedsData, null, null, ["planirani kraj prevoza je prošao; ispravite datume"]);
        }

        var notification = new RmpdNotification(
            new SentCarrier(settings!.CarrierName!.Trim(), settings.IdentityType!.Trim().ToUpperInvariant(), settings.IdentityNumber!.Trim(),
                settings.Street!.Trim(), settings.HouseNumber!.Trim(), settings.City!.Trim(), settings.PostalCode!.Trim(), carrierCountry!),
            d.Loaded ? d.Sender : null,
            d.Loaded ? d.Recipient : null,
            start,
            end.Value,
            load!,
            unload!,
            d.Loaded,
            d.Loaded ? d.DocumentType.Trim().ToUpperInvariant() : null,
            d.Loaded ? d.DocumentNumber!.Trim() : null,
            d.TransportType,
            d.PermitType,
            header,
            d.PermitType == RmpdPermitType.NotObliged ? d.NotObligedLegalBase!.Trim() : null,
            d.JourneyDirection == 2 ? d.PreviousRmpdNumber!.Trim().ToUpperInvariant() : null,
            d.JourneyDirection == 2 ? 2 : 1,
            entry,
            exit,
            startIn,
            endIn,
            truckCountry!,
            truck!.Registration,
            trailer is not null && RmpdXmlBuilder.Plate(trailer.Registration).Length >= 4 ? Country(d.TrailerCountry) ?? carrierCountry : null,
            trailer is not null && RmpdXmlBuilder.Plate(trailer.Registration).Length >= 4 ? trailer.Registration : null,
            truck.SentGeoLocatorNumber!,
            string.IsNullOrWhiteSpace(truck.SentFailoverLocatorNumber) ? null : truck.SentFailoverLocatorNumber,
            string.IsNullOrWhiteSpace(settings.FailoverEmail) ? null : settings.FailoverEmail.Trim(),
            string.IsNullOrWhiteSpace(d.Comments) ? null : d.Comments.Trim(),
            DocumentId(d.Id, d.Attempts + 1),
            settings.SignerFirstName!.Trim(),
            settings.SignerLastName!.Trim());

        var hash = RmpdXmlBuilder.DataHash(notification with { DocumentId = "", StartDate = plannedStart.Value });
        var send = updating ? RmpdStep.Update : RmpdStep.Register;

        if (plannedStart.Value > today.AddDays(DaysAhead))
        {
            return new RmpdPlan(RmpdStep.Wait, notification, hash, [],
                $"Šalje se automatski od {plannedStart.Value.AddDays(-DaysAhead):dd.MM.yyyy.} (RMPD prima prijavu najviše {DaysAhead} dana unapred).");
        }

        var step = d.Status switch
        {
            // Registered, data went missing for a while and is back as it was: nothing new to send.
            RmpdDeclarationStatus.NeedsData or RmpdDeclarationStatus.Ready when updating && hash == d.SentDataHash => RmpdStep.Nothing,
            RmpdDeclarationStatus.Registered or RmpdDeclarationStatus.Rejected when hash == d.SentDataHash => RmpdStep.Nothing,
            RmpdDeclarationStatus.Failed when hash == d.SentDataHash && d.LastSentAt is { } at && now - at < SentPlanner.RetryDelay(d.Attempts) => RmpdStep.Nothing,
            _ => send,
        };

        return new RmpdPlan(step, notification, hash, []);
    }

    /// <summary>DocumentId of the message: unique per notification and attempt (2–70 characters).</summary>
    public static string DocumentId(Guid id, int attempt) => $"PMC-R-{id:N}-{attempt}";

    private static void CheckParty(RmpdParty p, string label, List<string> missing)
    {
        if (Blank(p.Name, p.IdentityType, p.IdentityNumber, p.Street, p.HouseNumber, p.City, p.PostalCode) || Country(p.Country) is null)
        {
            missing.Add($"{label} (naziv, identifikator, adresa, država)");
            return;
        }

        var type = p.IdentityType!.Trim().ToUpperInvariant();
        if (type == "BRAK" && !string.Equals(p.IdentityNumber!.Trim(), "BRAK", StringComparison.OrdinalIgnoreCase))
        {
            missing.Add($"{label}: uz identifikator BRAK broj mora biti BRAK");
        }
        else if (type == "NIP" && !IsNip(p.IdentityNumber!))
        {
            missing.Add($"{label}: NIP nije ispravan (10 cifara, kontrolna cifra)");
        }
        else if (type != "BRAK" && p.IdentityNumber!.Trim().Length < 4)
        {
            missing.Add($"{label}: broj identifikatora (najmanje 4 znaka)");
        }

        if (Country(p.Country) == "PL" && !PolishPostalCode().IsMatch(p.PostalCode!.Trim()))
        {
            missing.Add($"{label}: poljski poštanski broj u obliku 00-000");
        }
    }

    private static RmpdPlace? CheckPlace(RmpdPlace p, string label, List<string> missing)
    {
        if (Blank(p.Street, p.HouseNumber, p.City, p.PostalCode, p.Province) || p.Latitude is null || p.Longitude is null)
        {
            missing.Add($"{label} (adresa, poštanski broj, vojvodstvo, koordinate)");
            return null;
        }

        if (!PolishPostalCode().IsMatch(p.PostalCode!.Trim()))
        {
            missing.Add($"{label}: poštanski broj u obliku 00-000");
            return null;
        }

        if (!InPolishBounds(p.Latitude.Value, p.Longitude.Value) || PolandGeo.ProvinceName(p.Province) is null)
        {
            missing.Add($"{label}: koordinate i vojvodstvo moraju biti u Poljskoj");
            return null;
        }

        return p;
    }

    private static RmpdBorder? CheckBorder(RmpdBorder b, string label, List<string> missing)
    {
        var withPosition = b.Latitude is { } lat && b.Longitude is { } lon && InPolishBounds(lat, lon) && PolandGeo.ProvinceName(b.Province) is not null;
        if (string.IsNullOrWhiteSpace(b.Place) || !withPosition && string.IsNullOrWhiteSpace(b.Road))
        {
            missing.Add($"{label} (naziv i put, ili naziv, vojvodstvo i koordinate)");
            return null;
        }

        return b;
    }

    /// <summary>Latitude 49.00–54.84 and longitude 14.12–24.16, as the schema bounds them.</summary>
    private static bool InPolishBounds(double lat, double lon) => lat is >= 49.0 and <= 54.84 && lon is >= 14.12 and <= 24.16;

    /// <summary>Polish NIP: 10 digits, weights 6 5 7 2 3 4 5 6 7, mod 11 equals the last digit.</summary>
    public static bool IsNip(string value)
    {
        value = value.Trim();
        if (value.Length != 10 || !value.All(char.IsAsciiDigit))
        {
            return false;
        }

        int[] w = [6, 5, 7, 2, 3, 4, 5, 6, 7];
        var sum = w.Select((x, i) => x * (value[i] - '0')).Sum() % 11;
        return sum != 10 && sum == value[9] - '0';
    }

    private static bool IsLocator(string? value)
        => SentXmlBuilder.IsGeoLocator(value) && !value!.TrimStart().StartsWith("A", StringComparison.OrdinalIgnoreCase);

    private static string? Country(string? value)
        => value is { } v && v.Trim().Length == 2 && v.Trim().All(char.IsAsciiLetter) ? RmpdDetector.CountryCode(v) : null;

    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;

    private static DateOnly? Day(DateTimeOffset? at, TimeZoneInfo zone)
        => at is { } a ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(a, zone).DateTime) : null;

    private static bool Blank(params string?[] values) => values.Any(string.IsNullOrWhiteSpace);

    [GeneratedRegex("^[0-9]{2}-[0-9]{3}$")]
    private static partial Regex PolishPostalCode();
}
