using ProMapCargo.OfflineRouting;

namespace ProMapCargo.Tests;

public sealed class LaneGuidanceTests
{
    [Fact]
    public void Left_turn_marks_the_left_lanes()
    {
        var lanes = LaneGuidance.For("left|left;through|through|right", "left");
        Assert.Equal([true, true, false, false], lanes.Select(l => l.Recommended));
    }

    [Fact]
    public void Exit_marks_the_exit_lane()
    {
        var lanes = LaneGuidance.For("through|through|slight_right", "slight-right");
        Assert.Equal([false, false, true], lanes.Select(l => l.Recommended));
    }

    [Fact]
    public void Straight_on_uses_through_and_untagged_lanes()
    {
        var lanes = LaneGuidance.For("left||none|right", "continue");
        Assert.Equal([false, true, true, false], lanes.Select(l => l.Recommended));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("left|left")]
    public void Nothing_is_shown_without_matching_data(string? tag)
    {
        // No data, or no lane goes where the route goes: no lane advice rather than a wrong one.
        Assert.Empty(LaneGuidance.For(tag, "right"));
    }
}
