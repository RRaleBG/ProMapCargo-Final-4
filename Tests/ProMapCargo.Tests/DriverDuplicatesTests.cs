using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Fleet;

namespace ProMapCargo.Tests;

/// <summary>A driver must not get a second profile (Nemanja Tomic, DRV-002 / DRV-0002, 2026-12-05).</summary>
public class DriverDuplicatesTests
{
    private static Driver Profile(string name, string phone, string license, string? email = null, Guid? user = null)
        => new() { Id = Guid.NewGuid(), FullName = name, Phone = phone, LicenseNumber = license, Email = email, UserId = user };

    [Fact]
    public void The_case_of_2026_12_05_is_found_by_the_name_of_a_profile_without_account()
    {
        var first = Profile("Nemanja Tomic", "+381606006337", "SRB-C-00002", "nemanja@vozac.com");

        // The second entry was typed again: other phone (a digit missing), licence and e-mail.
        var found = DriverDuplicates.Find([first], "Nemanja Tomić", "+38160600337", "SRB-C-002", "nemanjatomic@vozac.com");

        Assert.Same(first, found);
    }

    [Theory]
    [InlineData("Petar Petrović", "060/600-6337", "X", null)]            // same phone, other spelling
    [InlineData("Petar Petrović", "+381 11 222 333", "srb c 00002", null)] // same licence, other format
    [InlineData("Petar Petrović", "+381 11 222 333", "X", "NEMANJA@vozac.com")] // same e-mail
    public void The_same_phone_licence_or_email_is_the_same_driver(string name, string phone, string license, string? email)
    {
        var existing = Profile("Nemanja Tomic", "+381606006337", "SRB-C-00002", "nemanja@vozac.com", Guid.NewGuid());

        Assert.Same(existing, DriverDuplicates.Find([existing], name, phone, license, email));
    }

    [Fact]
    public void Two_people_with_the_same_name_both_with_accounts_are_allowed()
    {
        var existing = Profile("Marko Marković", "+381601111111", "A1", user: Guid.NewGuid());

        Assert.Null(DriverDuplicates.Find([existing], "Marko Marković", "+381602222222", "B2", "drugi@vozac.com"));
    }

    [Fact]
    public void A_profile_is_not_its_own_duplicate_when_it_is_changed()
    {
        var existing = Profile("Nemanja Tomic", "+381606006337", "SRB-C-00002");

        Assert.Null(DriverDuplicates.Find([existing], null, "+381606006337", "SRB-C-00002", null, existing.Id));
    }
}
