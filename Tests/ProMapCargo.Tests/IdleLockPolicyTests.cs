using ProMapCargo.Mobile.Services;

namespace ProMapCargo.Tests;

public class IdleLockPolicyTests
{
    [Fact]
    public void LocksAtTwoMinutesIncludingTimeInBackground()
    {
        var policy = new IdleLockPolicy(1000);
        Assert.False(policy.IsDue(120999, true, true, false));
        Assert.True(policy.IsDue(121000, true, true, false));
        Assert.True(policy.IsDue(900000, true, true, false));
    }

    [Fact]
    public void InteractionAndSuccessfulUnlockStartFreshInterval()
    {
        var policy = new IdleLockPolicy(0);
        policy.Reset(110000);
        Assert.False(policy.IsDue(120000, true, true, false));
        Assert.True(policy.IsDue(230000, true, true, false));
        policy.Reset(230000);
        Assert.False(policy.IsDue(230001, true, true, false));
    }

    [Fact]
    public void NavigationNeverLocksAndStoppingItGetsAFullIdleInterval()
    {
        var policy = new IdleLockPolicy(0);
        Assert.False(policy.IsDue(900000, true, true, true));
        policy.Reset(950000); // navigation state changes from active to stopped/arrived
        Assert.False(policy.IsDue(1069999, true, true, false));
        Assert.True(policy.IsDue(1070000, true, true, false));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void DisabledSettingOrSignedOutSessionDoesNotLock(bool enabled, bool signedIn)
    {
        var policy = new IdleLockPolicy(0);
        Assert.False(policy.IsDue(900000, enabled, signedIn, false));
        Assert.False(policy.IsDue(900001, true, true, false));
    }
}
