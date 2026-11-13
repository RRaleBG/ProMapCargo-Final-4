using ProMapCargo.Mobile.Models;
using ProMapCargo.Mobile.Services;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Windows.Input;

namespace ProMapCargo.Mobile.ViewModels;

// Turn-by-turn guidance: banner, next maneuver, lanes, voice prompts.
public partial class NavigationViewModel
{
    private void ToggleVoice()
    {
        VoiceGuidanceEnabled = !VoiceGuidanceEnabled;
        SafeUi.Run(async () =>
        {
            await notifier.ShowInfoAsync(VoiceGuidanceEnabled ? "Glasovno navođenje je uključeno." : "Glasovno navođenje je isključeno.");
            if (VoiceGuidanceEnabled)
            {
                await SpeakNextPromptAsync(force: true);
            }
        });
    }

    private void UpdateGuidanceBanner(int nextIndex, double? nextDistanceMeters, double? travelledMeters = null)
    {
        var next = RouteManeuvers[nextIndex];
        NextManeuverKind = (next.Type ?? "").Trim().ToLowerInvariant();
        // Street names come from the map data in Cyrillic; the app (banner, voice) is in Latin.
        NextManeuverRoad = Latin(!string.IsNullOrWhiteSpace(next.RoadName)
            ? next.RoadName!
            : !string.IsNullOrWhiteSpace(next.RoadRef) ? next.RoadRef! : next.Instruction);
        // The road being driven now: the one the previous maneuver turned onto.
        var current = nextIndex > 0 ? RouteManeuvers[nextIndex - 1] : null;
        CurrentRoadName = Latin(current is null ? ""
            : !string.IsNullOrWhiteSpace(current.RoadName) && !string.IsNullOrWhiteSpace(current.RoadRef) ? $"{current.RoadRef} · {current.RoadName}"
            : !string.IsNullOrWhiteSpace(current.RoadName) ? current.RoadName!
            : current.RoadRef ?? "");
        NextManeuverDistanceShort = nextDistanceMeters is null
            ? "—"
            : FormatDistance(nextDistanceMeters.Value);

        var hasThen = nextIndex + 1 < RouteManeuvers.Count;
        HasThenManeuver = hasThen;
        ThenManeuverKind = hasThen ? (RouteManeuvers[nextIndex + 1].Type ?? "").Trim().ToLowerInvariant() : "";

        if (routeTotalDistanceMeters > 0)
        {
            // On the route: the share of the drawn line still ahead, scaled to the route's
            // distance (one measure, so the figure no longer jumps at each maneuver).
            // Off the route: what is left after the next maneuver + the way to it.
            double remaining;
            if (travelledMeters is { } travelled && routeCumulativeMeters.Length > 1 && routeCumulativeMeters[^1] > 0)
            {
                var lineLength = routeCumulativeMeters[^1];
                remaining = routeTotalDistanceMeters * Math.Max(0, lineLength - travelled) / lineLength;
            }
            else
            {
                remaining = Math.Max(0, routeTotalDistanceMeters - next.DistanceFromRouteStartMeters)
                    + (nextDistanceMeters ?? 0);
            }

            remaining = Math.Min(remaining, routeTotalDistanceMeters);
            var seconds = routeTotalDurationSeconds * remaining / routeTotalDistanceMeters;
            RemainingDistanceText = FormatDistance(remaining);
            RemainingTimeText = FormatDuration(seconds);
            ArrivalTimeText = DateTime.Now.AddSeconds(seconds).ToString("HH:mm", CultureInfo.InvariantCulture);
        }
    }

    private static string FormatDistance(double meters) => meters switch
    {
        < 50 => $"{Math.Round(meters / 5) * 5:0} m",
        < 1000 => $"{Math.Round(meters / 10) * 10:0} m",
        < 10_000 => $"{meters / 1000:0.0} km",
        _ => $"{meters / 1000:0} km"
    };

    private static string FormatDuration(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours} h {time.Minutes} min" : $"{Math.Max(1, time.Minutes)} min";
    }

    /// <summary>
    /// Where each maneuver lies along the route line, measured like the truck's progress
    /// (same polyline, same distance formula). The server's distanceFromRouteStartMeters comes
    /// from graph edge lengths and drifted away from the drawn line over a long route: the
    /// "Za X m" was wrong and the turn arrow changed too early or too late.
    /// </summary>
    private void ComputeManeuverPositions()
    {
        var points = RoutePolylinePoints;
        if (points.Count < 2 || RouteManeuvers.Count == 0)
        {
            maneuverAlongMeters = [];
            return;
        }

        // A new route: the lengths of the previous one must not be reused (same point count).
        routeCumulativeForCount = -1;
        EnsureCumulativeMeters(points);
        var lineLength = routeCumulativeMeters[^1];
        var serverLength = RouteManeuvers[^1].DistanceFromRouteStartMeters;
        var positions = new double[RouteManeuvers.Count];
        var fromSegment = 0;
        var previous = 0d;

        for (var i = 0; i < RouteManeuvers.Count; i++)
        {
            var maneuver = RouteManeuvers[i];
            var match = MatchSegment(new GeoPoint(maneuver.Latitude, maneuver.Longitude), points, fromSegment);
            double along;
            if (match is { } found)
            {
                fromSegment = found.Segment;
                var segmentLength = routeCumulativeMeters[found.Segment + 1] - routeCumulativeMeters[found.Segment];
                along = routeCumulativeMeters[found.Segment] + found.Fraction * segmentLength;
            }
            else
            {
                // Not on the line (rare): the server distance, scaled to the drawn line.
                along = serverLength > 0 ? maneuver.DistanceFromRouteStartMeters * lineLength / serverLength : maneuver.DistanceFromRouteStartMeters;
            }

            // Maneuvers follow each other along the route.
            positions[i] = previous = Math.Max(previous, along);
        }

        maneuverAlongMeters = positions;
    }

    private double ManeuverAlongMeters(int index)
        => index < maneuverAlongMeters.Length ? maneuverAlongMeters[index] : RouteManeuvers[index].DistanceFromRouteStartMeters;

    private void EnsureCumulativeMeters(IReadOnlyList<GeoPoint> points)
    {
        if (routeCumulativeForCount == points.Count && routeCumulativeMeters.Length == points.Count)
        {
            return;
        }

        routeCumulativeMeters = new double[points.Count];
        for (var i = 1; i < points.Count; i++)
        {
            routeCumulativeMeters[i] = routeCumulativeMeters[i - 1] + Location.CalculateDistance(
                points[i - 1].Lat, points[i - 1].Lon, points[i].Lat, points[i].Lon, DistanceUnits.Kilometers) * 1000;
        }

        routeCumulativeForCount = points.Count;
        lastProgressSegment = 0;
    }

    /// <summary>
    /// Distance travelled along the route: the fix is projected onto the route segment it
    /// lies on (not snapped to the nearest vertex, which was off by up to half a segment and
    /// lost long straight segments entirely). The search starts at the last matched segment,
    /// so a route that passes the same place twice is matched on the pass ahead.
    /// Null when the truck is farther than <see cref="RouteMatchToleranceMeters"/> from the route.
    /// </summary>
    private double? RouteProgressMeters(GeoPoint position)
    {
        var points = RoutePolylinePoints;
        if (points.Count < 2)
        {
            return null;
        }

        EnsureCumulativeMeters(points);

        var match = MatchSegment(position, points, Math.Max(0, lastProgressSegment - 2))
            ?? MatchSegment(position, points, 0); // simulation restart, GPS jump backwards
        if (match is not { } found)
        {
            return null;
        }

        lastProgressSegment = found.Segment;
        var segmentLength = routeCumulativeMeters[found.Segment + 1] - routeCumulativeMeters[found.Segment];
        return routeCumulativeMeters[found.Segment] + found.Fraction * segmentLength;
    }

    private void UpdateTurnByTurnCard()
    {
        if (RouteManeuvers.Count == 0)
        {
            NextManeuverInstruction = "Nema podataka o manevrima";
            NextManeuverDistanceText = "—";
            NextManeuverType = "Nastavite pravo";
            NextManeuverSymbol = "↑";
            NextManeuverKind = "continue";
            NextManeuverDistanceShort = "—";
            NextManeuverRoad = "Izračunajte rutu za početak navođenja";
            HasThenManeuver = false;
            NextManeuverIndex = 0;
            NextManeuverProgress = 0;
            UpdateLaneRibbon(NextManeuverSymbol);
            RaisePropertyChanged(nameof(NextManeuverStepText));
            return;
        }

        if (CurrentLocation is null)
        {
            var first = RouteManeuvers[0];
            NextManeuverInstruction = Latin(first.Instruction);
            NextManeuverDistanceText = "Čeka se GPS";
            NextManeuverType = ToManeuverLabel(first.Type);
            NextManeuverSymbol = ToManeuverSymbol(first.Type);
            UpdateGuidanceBanner(RouteManeuvers.Count > 1 ? 1 : 0, null);
            // No fix: no distance to speak (a forced prompt read out double.MaxValue).
            nextManeuverDistanceMeters = double.NaN;
            NextManeuverIndex = 1;
            NextManeuverProgress = 0;
            maneuverInitialDistanceMeters = 1;
            UpdateLaneRibbon(NextManeuverSymbol);
            RaisePropertyChanged(nameof(NextManeuverStepText));
            return;
        }

        // TomTom-style: the next maneuver is the first one AHEAD of the truck along
        // the route, not the nearest one (the nearest is often the turn just passed).
        int nextIndex;
        double nextDistance;
        var progress = RouteProgressMeters(CurrentLocation);

        if (progress is { } travelled)
        {
            nextIndex = RouteManeuvers.Count - 1;
            for (var i = 0; i < RouteManeuvers.Count; i++)
            {
                if (ManeuverAlongMeters(i) > travelled + ManeuverPassedToleranceMeters)
                {
                    nextIndex = i;
                    break;
                }
            }

            nextDistance = Math.Max(0, ManeuverAlongMeters(nextIndex) - travelled);
        }
        else
        {
            // Off the route: fall back to the nearest maneuver in a straight line.
            var closestIndex = 0;
            var closestDistance = double.MaxValue;

            for (var i = 0; i < RouteManeuvers.Count; i++)
            {
                var maneuver = RouteManeuvers[i];
                var distance = Location.CalculateDistance(
                    CurrentLocation.Lat,
                    CurrentLocation.Lon,
                    maneuver.Latitude,
                    maneuver.Longitude,
                    DistanceUnits.Kilometers) * 1000;

                if (distance < closestDistance)
                {
                    closestDistance = distance;
                    closestIndex = i;
                }
            }

            nextIndex = closestDistance <= ManeuverArrivalThresholdMeters && closestIndex + 1 < RouteManeuvers.Count
                ? closestIndex + 1
                : closestIndex;
            nextDistance = Location.CalculateDistance(
                CurrentLocation.Lat,
                CurrentLocation.Lon,
                RouteManeuvers[nextIndex].Latitude,
                RouteManeuvers[nextIndex].Longitude,
                DistanceUnits.Kilometers) * 1000;
        }

        var nextManeuver = RouteManeuvers[nextIndex];

        var maneuverChanged = NextManeuverIndex != nextIndex + 1;
        if (maneuverChanged)
        {
            maneuverInitialDistanceMeters = Math.Max(nextDistance, 1);
            lastSpokenStage = -1;
        }

        nextManeuverDistanceMeters = nextDistance;
        NextManeuverInstruction = Latin(nextManeuver.Instruction);
        NextManeuverDistanceText = nextDistance < 1000
            ? $"Za {nextDistance:0} m"
            : $"Za {nextDistance / 1000:0.0} km";
        NextManeuverType = ToManeuverLabel(nextManeuver.Type);
        NextManeuverSymbol = ToManeuverSymbol(nextManeuver.Type);
        UpdateGuidanceBanner(nextIndex, nextDistance, progress);
        NextManeuverIndex = nextIndex + 1;
        NextManeuverProgress = Math.Clamp(1d - (nextDistance / Math.Max(maneuverInitialDistanceMeters, 1)), 0d, 1d);
        UpdateLaneRibbon(NextManeuverSymbol);
        RaisePropertyChanged(nameof(NextManeuverStepText));
        _ = SpeakNextPromptAsync();
    }

    private void UpdateLaneRibbon(string primarySymbol)
    {
        var lanes = primarySymbol switch
        {
            "←" or "↖" => new List<LaneCue>
            {
                new("←", "#10B981", "#1C5448", "#031712"),
                new("↑", "#10382F", "#1C5448", "#94A3B8"),
                new("↑", "#10382F", "#1C5448", "#94A3B8")
            },
            "→" or "↗" => new List<LaneCue>
            {
                new("↑", "#10382F", "#1C5448", "#94A3B8"),
                new("↑", "#10382F", "#1C5448", "#94A3B8"),
                new("→", "#10B981", "#1C5448", "#031712")
            },
            "⤵" => new List<LaneCue>
            {
                new("⤵", "#10B981", "#1C5448", "#031712"),
                new("↑", "#10382F", "#1C5448", "#94A3B8"),
                new("↑", "#10382F", "#1C5448", "#94A3B8")
            },
            _ => new List<LaneCue>
            {
                new("↑", "#10382F", "#1C5448", "#94A3B8"),
                new("↑", "#10B981", "#1C5448", "#031712"),
                new("↑", "#10382F", "#1C5448", "#94A3B8")
            }
        };

        ReplaceItems(LaneRibbon, lanes);
    }

    /// <summary>
    /// Speaks the next maneuver when the truck passes one of <see cref="PromptDistances"/>
    /// (once each), or right away with <paramref name="force"/> (voice switched on). Called
    /// on every GPS fix, so it must stay silent between those points.
    /// </summary>
    private async Task SpeakNextPromptAsync(bool force = false)
    {
        if (!VoiceGuidanceEnabled || IsSpeakingPrompt || RouteManeuvers.Count == 0 || NextManeuverIndex == 0)
        {
            return;
        }

        var currentIndex = Math.Clamp(NextManeuverIndex - 1, 0, RouteManeuvers.Count - 1);
        var distance = nextManeuverDistanceMeters;
        // Stage = how many prompt distances the truck has already passed for this maneuver.
        var stage = PromptDistances.Count(threshold => distance <= threshold);
        var newManeuver = currentIndex != lastSpokenManeuverIndex;

        if (!force)
        {
            if (!newManeuver && stage <= lastSpokenStage)
            {
                return;
            }

            // A new maneuver far ahead: no prompt yet, the first one comes at 2 km.
            if (stage == 0)
            {
                lastSpokenManeuverIndex = currentIndex;
                lastSpokenStage = 0;
                return;
            }
        }

        var prompt = stage switch
        {
            _ when !double.IsFinite(distance) => NextManeuverInstruction,
            >= 5 => NextManeuverInstruction,
            0 => $"Za {distance / 1000:0} kilometara, {NextManeuverInstruction}",
            1 => $"Za 2 kilometra, {NextManeuverInstruction}",
            2 => $"Za 1 kilometar, {NextManeuverInstruction}",
            _ => $"Za {PromptDistances[stage - 1]:0} metara, {NextManeuverInstruction}",
        };

        lastSpokenManeuverIndex = currentIndex;
        lastSpokenStage = stage;

        speechCts?.Cancel();
        speechCts = new CancellationTokenSource();
        try
        {
            IsSpeakingPrompt = true;
            serbianLocale ??= (await TextToSpeech.Default.GetLocalesAsync())
                .FirstOrDefault(locale => locale.Language.StartsWith("sr", StringComparison.OrdinalIgnoreCase));
            await TextToSpeech.Default.SpeakAsync(prompt, new SpeechOptions { Locale = serbianLocale }, speechCts.Token);
        }
        catch
        {
            // Muted meanwhile, or no speech engine: navigation goes on without voice.
        }
        finally
        {
            IsSpeakingPrompt = false;
        }
    }

    private static string ToManeuverLabel(string? maneuverType)
    {
        return maneuverType?.Trim().ToLowerInvariant() switch
        {
            "left" or "turn-left" => "Skrenite levo",
            "right" or "turn-right" => "Skrenite desno",
            "slight-left" => "Blago levo",
            "slight-right" => "Blago desno",
            "sharp-left" => "Oštro levo",
            "sharp-right" => "Oštro desno",
            "uturn" or "u-turn" => "Polukružno okretanje",
            "arrive" or "destination" => "Stigli ste na odredište",
            "roundabout" => "Uđite u kružni tok",
            _ => "Nastavite pravo"
        };
    }

    private static string ToManeuverSymbol(string? maneuverType)
    {
        return maneuverType?.Trim().ToLowerInvariant() switch
        {
            "left" or "turn-left" => "←",
            "right" or "turn-right" => "→",
            "slight-left" => "↖",
            "slight-right" => "↗",
            "sharp-left" => "↙",
            "sharp-right" => "↘",
            "uturn" or "u-turn" => "⤵",
            "arrive" or "destination" => "◉",
            "roundabout" => "⟳",
            _ => "↑"
        };
    }

    private static string Latin(string? text) => ProMapCargo.OfflineRouting.TextNormalizer.ToSerbianLatin(text);
}
