namespace ProMapCargo.Mobile.Maps;

/// <summary>
/// The truck's place along the route between two GPS fixes. A fix is already old when it
/// arrives and the next one is a second away, so the truck is drawn where it is by now (last
/// fix + speed) and a difference is worked off over time, never in one jump.
/// </summary>
public sealed class TruckMotion
{
    // No fix for this long (tunnel, lost signal): the truck stops on the map instead of driving on alone.
    private const double PredictSeconds = 2.5;
    private const double CorrectionSeconds = 0.6;
    private const double JumpMeters = 150;

    private double fixDistance;
    private double speed;
    private double age;

    public double Distance { get; private set; }

    public bool Started { get; private set; }

    /// <summary>Speed in m/s; 0 is a truck that stands.</summary>
    public void Fix(double distance, double metersPerSecond)
    {
        (fixDistance, speed, age) = (distance, Math.Max(0, metersPerSecond), 0);
        if (!Started || Math.Abs(distance - Distance) > JumpMeters)
        {
            Distance = distance;
            Started = true;
        }
    }

    public void Stop() => Started = false;

    /// <summary>One frame further; true while the truck still moves on the map.</summary>
    public bool Step(double seconds, double routeLength)
    {
        var before = Expected(routeLength);
        age += seconds;
        var now = Expected(routeLength);
        var left = now - Distance;
        var step = left * FollowCamera.Share(seconds, CorrectionSeconds) + (now - before);
        if (left > 0)
        {
            step = Math.Min(step, left);
        }
        else if (speed > 1)
        {
            // Too far ahead: wait for the truck, a moving truck never slides backwards.
            step = Math.Max(step, 0);
        }

        Distance = Math.Clamp(Distance + step, 0, routeLength);
        return now > before || Math.Abs(now - Distance) > 0.3;
    }

    private double Expected(double routeLength)
        => Math.Min(routeLength, fixDistance + speed * Math.Min(age, PredictSeconds));
}

/// <summary>How the camera looks at the road ahead of the truck (zooms as on the web map).</summary>
public static class FollowCamera
{
    /// <param name="Anchor">Where the truck stands on the screen, as a share of its height: the lower, the more road ahead.</param>
    public readonly record struct View(double Zoom, double Pitch, double Anchor);

    private static readonly (double Kph, View View)[] BySpeed =
    [
        (0, new(17.4, 50, 0.62)),
        (30, new(17.2, 52, 0.64)),
        (50, new(16.9, 55, 0.66)),
        (70, new(16.4, 58, 0.69)),
        (90, new(15.9, 60, 0.71)),
    ];

    // Before a turn: near and steeper from above, so the junction is seen as on a plan.
    private static readonly View Turn = new(17.5, 45, 0.66);

    /// <param name="metersToTurn">Along the road; null without a turn ahead.</param>
    /// <param name="turnsClose">Another turn follows right after the next one (dense streets).</param>
    public static View For(double speedKph, double? metersToTurn, bool turnsClose)
    {
        var view = At(speedKph);
        if (metersToTurn is not { } meters)
        {
            return view;
        }

        // About 14 s before the turn, at least 120 m; with two turns in a row earlier.
        var from = Math.Clamp(speedKph / 3.6 * 14, 120, 350) * (turnsClose ? 1.4 : 1);
        var share = Math.Clamp((from - meters) / (from * 0.55), 0, 1);
        share = share * share * (3 - 2 * share);
        return Mix(view, Turn with { Zoom = Math.Max(view.Zoom, Turn.Zoom) }, share);
    }

    /// <summary>How far ahead the road's direction is taken: at speed further, so small bends do not shake the map.</summary>
    public static double BearingAhead(double speedKph) => Math.Clamp(speedKph / 3.6 * 1.6, 20, 45);

    /// <summary>The part of a difference closed in one frame; the same movement at 30, 60 or 120 frames a second.</summary>
    public static double Share(double seconds, double timeConstant) => 1 - Math.Exp(-seconds / timeConstant);

    /// <summary>The next direction of the map: eased, and never faster than the eye can follow.</summary>
    public static double EaseBearing(double bearing, double target, double seconds)
    {
        const double maxPerSecond = 100;
        var step = RouteTrack.Turn(bearing, target) * Share(seconds, 0.35);
        return (bearing + Math.Clamp(step, -maxPerSecond * seconds, maxPerSecond * seconds) + 360) % 360;
    }

    public static View Ease(View view, View target, double seconds) => Mix(view, target, Share(seconds, 0.9));

    private static View At(double kph)
    {
        for (var i = 1; i < BySpeed.Length; i++)
        {
            if (kph < BySpeed[i].Kph)
            {
                var (from, to) = (BySpeed[i - 1], BySpeed[i]);
                return Mix(from.View, to.View, Math.Max(0, (kph - from.Kph) / (to.Kph - from.Kph)));
            }
        }

        return BySpeed[^1].View;
    }

    private static View Mix(View a, View b, double t) => new(
        a.Zoom + (b.Zoom - a.Zoom) * t,
        a.Pitch + (b.Pitch - a.Pitch) * t,
        a.Anchor + (b.Anchor - a.Anchor) * t);
}
