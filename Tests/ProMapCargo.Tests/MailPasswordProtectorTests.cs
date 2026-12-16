using Microsoft.AspNetCore.DataProtection;
using ProMapCargo.Api.Services.Mail;

namespace ProMapCargo.Tests;

public class MailPasswordProtectorTests
{
    [Fact]
    public void RoundTrip_AndPrefix()
    {
        var protector = new MailPasswordProtector(new EphemeralDataProtectionProvider());

        var stored = protector.Protect("s3cret");

        Assert.StartsWith("dp1:", stored);
        Assert.DoesNotContain("s3cret", stored);
        Assert.Equal("s3cret", protector.Unprotect(stored));
    }

    [Fact]
    public void Unprotect_WithOtherKeys_Throws()
    {
        var stored = new MailPasswordProtector(new EphemeralDataProtectionProvider()).Protect("s3cret");

        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(
            () => new MailPasswordProtector(new EphemeralDataProtectionProvider()).Unprotect(stored));
    }
}
