using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Data;

public static class TransporterProfileDefaults
{
    public static async Task<IReadOnlyList<TransporterProfile>> EnsureAsync(ProMapCargoDbContext db, Guid companyId, CancellationToken ct)
    {
        var profiles = await db.TransporterProfiles.Where(x => x.CompanyId == companyId).OrderBy(x => x.Name).ToListAsync(ct);
        AddIfMissing(profiles, companyId, new TransporterProfile
        {
            Name = "SMICOM",
            LegalName = "SMICOM DOO",
            TaxNumber = "100493579",
            Address = "Milićevo Selo bb",
            PostalCode = "31210",
            City = "Požega",
            SignerFirstName = "Saša",
            SignerLastName = "Smiljanić",
            IsInvoiceIssuer = profiles.Count == 0,
        });
        AddIfMissing(profiles, companyId, new TransporterProfile
        {
            Name = "SMILJANIĆ-KOMERC",
            LegalName = "SMILJANIĆ-KOMERC PRIVREDNO DRUŠTVO DOO ZA PROIZVODNJU TRANSPORT PROMET I USLUGE",
            TaxNumber = "102934385",
            RegistrationNumber = "17502484",
            Address = "Nikole Pašića 103",
            PostalCode = "31210",
            City = "Požega",
            DispatchPhone = "+381 31 3150-071",
            Email = "transport@smiljanickomerc.rs",
            SignerFirstName = "Saša",
            SignerLastName = "Smiljanić",
        });

        if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(ct);
        return profiles;
    }

    private static void AddIfMissing(List<TransporterProfile> profiles, Guid companyId, TransporterProfile profile)
    {
        if (profiles.Any(x => x.TaxNumber == profile.TaxNumber)) return;
        profile.Id = Guid.NewGuid();
        profile.CompanyId = companyId;
        profiles.Add(profile);
    }
}
