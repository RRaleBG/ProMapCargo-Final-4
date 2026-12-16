using System.Text.Json;
using System.Text.Json.Nodes;

namespace ProMapCargo.Mobile.Maps;

/// <summary>The web map's style (wwwroot/styles, the same files) made ready for MapLibre Native.</summary>
public static class MapStyle
{
    public const string TurnSource = "promap-turn";
    public const string DestinationSource = "promap-destination";
    public const string BanSource = "promap-truck-bans";

    // The route: each line once for the part near the truck, which changes with every move, and
    // once for the rest of the route (NavigationMapView.DrawProgress).
    public const string PassedSource = "route-passed";
    public const string RemainingSource = "route-main";
    public const string AlertSource = "route-restrictions";
    public const string Near = "-near";

    /// <summary>The road through the next turn, with an arrow at its end.</summary>
    public const string TurnLineSource = "route-turn";
    /// <summary>Signs where a ban or a limit on the route starts.</summary>
    public const string SignSource = "route-signs";
    /// <summary>Fuel, truck parking, borders and warehouses along the route.</summary>
    public const string PlaceSource = "route-poi";
    /// <summary>The place chosen in the search or tapped on the map.</summary>
    public const string TargetSource = "search-target";

    /// <summary>Layers whose icons can be tapped, as the library wants them (comma-separated).</summary>
    public const string TapLayers = "search-target,route-signs,route-poi,poi-fuel,poi-parking,poi-car-wash,poi-charging,poi-police,poi-hospital";

    public const string EmptyCollection = """{"type":"FeatureCollection","features":[]}""";

    /// <param name="webStyle">The style file of the web map.</param>
    /// <param name="tilesUrl">Where the map archive is: "file:///…" (installed region) or the server's http address.</param>
    /// <param name="glyphsUrl">Folder of the label fonts (Tools/native-map/build-assets.mjs), ending with a slash.</param>
    /// <param name="zoomShift">
    /// MapLibre Native draws here in physical pixels while the style counts in CSS pixels, so
    /// the same view has a zoom higher by log2(density); every zoom in the style moves with it
    /// and every size (text, lines, icons) grows by the density.
    /// </param>
    public static string Build(string webStyle, string tilesUrl, string glyphsUrl, double zoomShift)
    {
        var style = JsonNode.Parse(webStyle)!.AsObject();
        style["glyphs"] = glyphsUrl + "{fontstack}/{range}.pbf";
        style["sprite"] = "asset://map/sprite";

        var sources = style["sources"]!.AsObject();
        sources["openmaptiles"]!["url"] = "pmtiles://" + tilesUrl;
        foreach (var name in new[]
                 {
                     TurnSource, DestinationSource, BanSource, PassedSource, PassedSource + Near,
                     RemainingSource + Near, AlertSource + Near, TurnLineSource, SignSource, PlaceSource, TargetSource,
                 })
        {
            sources[name] = new JsonObject { ["type"] = "geojson", ["data"] = JsonNode.Parse(EmptyCollection) };
        }

        var layers = style["layers"]!.AsArray();
        PrepareForDriving(layers);

        // From below: roads, buildings, bans, the route, all names and icons, the signs of the route.
        var firstLabel = layers.TakeWhile(node => node!["type"]!.GetValue<string>() != "symbol").Count();
        var below = JsonNode.Parse(BanLayers)!.AsArray().Concat(RouteLayers(layers)).Concat(JsonNode.Parse(TurnLineLayers)!.AsArray());
        foreach (var layer in below.Select(node => node!.DeepClone()).ToList())
        {
            layers.Insert(firstLabel++, layer);
        }

        foreach (var layer in JsonNode.Parse(TopLayers)!.AsArray().ToList())
        {
            layers.Add(layer!.DeepClone());
        }

        var density = Math.Pow(2, zoomShift);
        foreach (var layer in layers.Select(node => node!.AsObject()))
        {
            foreach (var key in new[] { "minzoom", "maxzoom" })
            {
                if (layer[key] is JsonValue zoom)
                {
                    layer[key] = Math.Max(0, zoom.GetValue<double>() + zoomShift);
                }
            }

            foreach (var group in new[] { "layout", "paint" })
            {
                foreach (var property in layer[group]?.AsObject().ToList() ?? [])
                {
                    ShiftZoom(property.Value, zoomShift);
                }
            }

            ShiftZoom(layer["filter"], zoomShift);
            ScaleSizes(layer, density);

            if (layer["layout"]?["text-font"] is JsonArray fonts)
            {
                var italic = fonts[0]!.GetValue<string>().Contains("Italic", StringComparison.Ordinal);
                layer["layout"]!["text-font"] = new JsonArray(italic ? "italic" : "regular");
            }
        }

        return style.ToJsonString();
    }

    // Sizes in pixels with the value the style specification gives when a layer has none (0 = nothing to scale).
    private static readonly (string Type, string Group, string Name, double Default)[] Sizes =
    [
        ("line", "paint", "line-width", 1), ("line", "paint", "line-gap-width", 0),
        ("line", "paint", "line-offset", 0), ("line", "paint", "line-blur", 0),
        ("circle", "paint", "circle-radius", 5), ("circle", "paint", "circle-stroke-width", 0),
        ("symbol", "layout", "text-size", 16), ("symbol", "layout", "text-padding", 2),
        ("symbol", "layout", "icon-size", 1), ("symbol", "layout", "icon-padding", 2),
        ("symbol", "layout", "symbol-spacing", 250), ("symbol", "layout", "icon-text-fit-padding", 0),
        ("symbol", "paint", "text-halo-width", 0), ("symbol", "paint", "text-halo-blur", 0),
    ];

    private static void ScaleSizes(JsonObject layer, double factor)
    {
        // An icon stretched around its text (road numbers) already grows with the text.
        var fitted = layer["layout"]?["icon-text-fit"] is JsonValue fit && fit.GetValue<string>() != "none";
        foreach (var (type, group, name, standard) in Sizes)
        {
            if (layer["type"]!.GetValue<string>() != type || (fitted && name == "icon-size"))
            {
                continue;
            }

            var value = layer[group]?[name];
            if (value is null && standard == 0)
            {
                continue;
            }

            if (layer[group] is null)
            {
                layer[group] = new JsonObject();
            }

            layer[group]![name] = Scaled(value ?? JsonValue.Create(standard), factor);
        }
    }

    // The outputs are multiplied, not the whole expression: "zoom" may only stand at the top.
    private static JsonNode Scaled(JsonNode value, double factor)
    {
        if (value is JsonValue)
        {
            return JsonValue.Create(value.GetValue<double>() * factor);
        }

        var copy = value.DeepClone();
        if (copy is JsonObject function)
        {
            foreach (var stop in function["stops"]!.AsArray())
            {
                stop![1] = Scaled(stop[1]!, factor);
            }

            return copy;
        }

        var items = copy.AsArray();
        if (items[0]!.GetValueKind() == JsonValueKind.Number)
        {
            for (var i = 0; i < items.Count; i++)
            {
                items[i] = Scaled(items[i]!, factor);
            }

            return items;
        }

        var name = items[0]!.GetValue<string>();
        var first = name.StartsWith("interpolate", StringComparison.Ordinal) ? 4 : name == "step" ? 2 : -1;
        if (first < 0)
        {
            return new JsonArray("*", JsonValue.Create(factor), copy);
        }

        for (var i = first; i < items.Count; i += 2)
        {
            items[i] = Scaled(items[i]!, factor);
        }

        return items;
    }

    // ["interpolate", type, ["zoom"], z, v, …], ["step", ["zoom"], v, z, v, …] and the older
    // {"stops": [[z, v], …]}, wherever they are nested.
    private static void ShiftZoom(JsonNode? node, double shift)
    {
        if (node is JsonObject function)
        {
            if (function["stops"] is JsonArray stops && function["property"] is null)
            {
                foreach (var stop in stops)
                {
                    stop![0] = stop[0]!.GetValue<double>() + shift;
                }
            }

            return;
        }

        if (node is not JsonArray expression || expression.Count == 0)
        {
            return;
        }

        var name = expression[0] is JsonValue first && first.GetValueKind() == JsonValueKind.String ? first.GetValue<string>() : "";
        if ((name.StartsWith("interpolate", StringComparison.Ordinal) && IsZoom(expression[2])) ||
            (name == "step" && IsZoom(expression[1])))
        {
            for (var i = 3; i < expression.Count - 1; i += 2)
            {
                expression[i] = expression[i]!.GetValue<double>() + shift;
            }
        }

        foreach (var child in expression.ToList())
        {
            if (child is JsonArray)
            {
                ShiftZoom(child, shift);
            }
        }
    }

    private static bool IsZoom(JsonNode? node)
        => node is JsonArray { Count: 1 } array && array[0]!.GetValueKind() == JsonValueKind.String && array[0]!.GetValue<string>() == "zoom";

    // Places of no use behind the wheel, which only cover street names, and the web planner's
    // layers without content here.
    private static readonly HashSet<string> NotForDriving =
    [
        "poi-mall", "poi-university", "poi-attraction", "poi-sports", "poi-park", "poi-castle",
        "poi-cemetery", "poi-exhibition", "poi-events", "poi-label",
        "route-alternative-casing", "route-alternative", "route-warning-point",
    ];

    // MapLibre gives the room on the screen to the later layer first: streets before other
    // places, road numbers before streets, towns before both, fuel and parking before all.
    private static readonly string[] Importance =
    [
        "road-name-label", "road-name-label-detail", "road-shield-tertiary", "road-shield-secondary", "road-shield-primary",
        "road-shield-trunk", "road-shield-motorway", "place-village", "place-town", "place-city", "place-city-capital",
        "poi-parking", "poi-fuel",
    ];

    private static void PrepareForDriving(JsonArray layers)
    {
        foreach (var layer in layers.Where(node => NotForDriving.Contains(Id(node))).ToList())
        {
            layers.Remove(layer);
        }

        foreach (var id in Importance)
        {
            layers.Add(Take(layers, id));
        }

        // Buildings under every name and under the route, which stays whole behind a tall block.
        var flat = Take(layers, "buildings");
        var solid = Take(layers, "buildings-3d");
        var firstLabel = layers.TakeWhile(node => node!["type"]!.GetValue<string>() != "symbol").Count();
        layers.Insert(firstLabel, flat);
        layers.Insert(firstLabel + 1, solid);

        // The same pictures as the route's own list; smaller, as these are beside the route too.
        foreach (var (id, icon) in new[] { ("poi-fuel", "truck-fuel"), ("poi-parking", "truck-parking") })
        {
            var layout = layers.First(node => Id(node) == id)!["layout"]!;
            layout["icon-image"] = icon;
            layout["icon-anchor"] = "bottom";
            layout["icon-size"] = JsonNode.Parse("""["interpolate",["linear"],["zoom"],11,0.45,16,0.6]""");
            layout["text-offset"] = new JsonArray(0.0, 0.2);
        }

        foreach (var id in new[] { "road-name-label", "road-name-label-detail" })
        {
            var layout = layers.First(node => Id(node) == id)!["layout"]!;
            // Facing the driver: written flat on the road they cannot be read at this tilt.
            layout["text-pitch-alignment"] = "viewport";
            layout["text-size"] = JsonNode.Parse("""["interpolate",["linear"],["zoom"],10,10,14,13,16,16,18,19]""");
            layout["text-padding"] = 10.0;
            layout["text-max-angle"] = 28.0;
        }
    }

    // The driven part grey, what is left in the route's colour, bans and limits over it. What
    // is left lies above the grey, or a route that returns by the same road would hide it.
    private static List<JsonObject> RouteLayers(JsonArray layers)
    {
        var casing = Take(layers, "route-main-casing");
        var main = Take(layers, "route-main");
        var alert = Take(layers, "route-restriction");
        var alertCasing = TakeOrCopy(layers, "route-restriction-casing", alert);
        var alertGlow = TakeOrCopy(layers, "route-restriction-glow", alert);
        // The edge of the route is white in the day style only.
        var dark = casing["paint"]!["line-color"]!.GetValue<string>() != "#ffffff";
        if (!dark)
        {
            main["paint"]!["line-color"] = "#0b8f5f";
            alertCasing["paint"]!["line-color"] = "#450a0a";
        }

        // Widths of the dark style (promap-dark3.json) in the day style too.
        main["paint"]!["line-width"] = JsonNode.Parse("""["interpolate",["exponential",1.2],["zoom"],8,5.8,16,11.5,19,24]""");
        casing["paint"]!["line-width"] = JsonNode.Parse("""["interpolate",["exponential",1.2],["zoom"],8,8,16,15,19,30]""");
        alert["paint"]!["line-width"] = JsonNode.Parse("""["interpolate",["exponential",1.2],["zoom"],8,7.2,16,13.5,19,26]""");
        alertCasing["paint"]!["line-width"] = JsonNode.Parse("""["interpolate",["exponential",1.2],["zoom"],8,10,16,18,19,33]""");
        alertGlow["paint"]!["line-width"] = JsonNode.Parse("""["interpolate",["exponential",1.2],["zoom"],8,13,16,23,19,42]""");

        var passed = main.DeepClone().AsObject();
        passed["id"] = "route-passed";
        passed["source"] = PassedSource;
        passed["paint"]!["line-color"] = dark ? "#4b5a66" : "#9aa5b1";

        // Red: the truck may not pass. Amber: it may concern only some of the roads.
        alert["paint"]!["line-color"] = JsonNode.Parse("""["case",["==",["get","hard"],true],"#ef4444","#f97316"]""");
        alertGlow["paint"]!["line-color"] = JsonNode.Parse("""["case",["==",["get","hard"],true],"#fca5a5","#fdba74"]""");

        var all = new List<JsonObject>();
        foreach (var layer in new[] { passed, casing, main, alertGlow, alertCasing, alert })
        {
            // Opaque, or the round ends show where the two parts of a line meet.
            layer["paint"]!["line-opacity"] = layer == alertGlow ? 0.35 : 1.0;
            var near = layer.DeepClone().AsObject();
            near["id"] = Id(layer) + Near;
            near["source"] = layer["source"]!.GetValue<string>() + Near;
            all.Add(layer);
            all.Add(near);
        }

        return all;
    }

    private static string Id(JsonNode? layer) => layer!["id"]!.GetValue<string>();

    private static JsonObject Take(JsonArray layers, string id)
    {
        var layer = layers.First(node => Id(node) == id)!.AsObject();
        layers.Remove(layer);
        return layer;
    }

    /// <summary>The day style has the red line only: its edge and glow are made from that one.</summary>
    private static JsonObject TakeOrCopy(JsonArray layers, string id, JsonObject model)
    {
        if (layers.Any(node => Id(node) == id))
        {
            return Take(layers, id);
        }

        var copy = model.DeepClone().AsObject();
        copy["id"] = id;
        return copy;
    }

    // White through the junction, over the route and any red: the one thing to find at a glance.
    private const string TurnLineLayers = """
        [
          {"id":"route-turn-casing","type":"line","source":"route-turn","minzoom":13,
           "layout":{"line-cap":"round","line-join":"round"},
           "paint":{"line-color":"#01120d","line-width":["interpolate",["linear"],["zoom"],13,4,15,6,17,9,19,15]}},
          {"id":"route-turn","type":"line","source":"route-turn","minzoom":13,
           "layout":{"line-cap":"round","line-join":"round"},
           "paint":{"line-color":"#ffffff","line-width":["interpolate",["linear"],["zoom"],13,2,15,3.5,17,5.5,19,10]}}
        ]
        """;

    // As in promap-truck-bans.js: a red dashed border, a light fill while the ban is in force.
    private const string BanLayers = """
        [
          {"id":"promap-truck-bans-fill","type":"fill","source":"promap-truck-bans",
           "filter":["==",["get","active"],true],
           "paint":{"fill-color":"#7f1d1d","fill-opacity":["case",["to-boolean",["get","nationwide"]],0.16,0.08]}},
          {"id":"promap-truck-bans-line","type":"line","source":"promap-truck-bans",
           "paint":{"line-color":"#dc2626","line-width":["case",["to-boolean",["get","active"]],3,2],
                    "line-opacity":["case",["to-boolean",["get","active"]],1,0.8],"line-dasharray":[3,2]}}
        ]
        """;

    // Icons from Tools/native-map/build-assets.mjs. A sign of the route is always shown; the
    // places give way to each other by "rank" (the lower, the more important).
    private const string TopLayers = """
        [
          {"id":"route-turn-head","type":"symbol","source":"promap-turn","minzoom":13,
           "layout":{"icon-image":["get","icon"],"icon-rotate":["get","bearing"],
                     "icon-size":["interpolate",["linear"],["zoom"],13,0.45,15,0.6,17,0.95,19,1.5],
                     "icon-rotation-alignment":"map","icon-pitch-alignment":"map",
                     "icon-allow-overlap":true,"icon-ignore-placement":true}},
          {"id":"route-poi","type":"symbol","source":"route-poi","minzoom":8,
           "layout":{"icon-image":["concat","truck-",["get","kind"]],
                     "icon-size":["interpolate",["linear"],["zoom"],8,0.5,12,0.65,16,0.85],
                     "icon-anchor":"bottom","icon-padding":3,"symbol-sort-key":["get","rank"],
                     "text-field":["step",["zoom"],"",13,["get","name"]],"text-font":["Noto Sans Regular"],
                     "text-size":12,"text-anchor":"top","text-offset":[0,0.2],"text-max-width":9,"text-optional":true},
           "paint":{"text-color":"#eef7f5","text-halo-color":"#06100e","text-halo-width":2}},
          {"id":"route-signs","type":"symbol","source":"route-signs",
           "layout":{"icon-image":["concat","truck-",["get","kind"]],
                     "icon-size":["interpolate",["linear"],["zoom"],6,0.55,12,0.8,16,1.05],
                     "icon-allow-overlap":true,"icon-ignore-placement":true,
                     "text-field":["get","sign"],"text-font":["Noto Sans Regular"],
                     "text-size":["interpolate",["linear"],["zoom"],6,8,12,12,16,15.5],
                     "text-allow-overlap":true,"text-ignore-placement":true},
           "paint":{"text-color":"#111827","text-halo-color":"#111827","text-halo-width":0.4}},
          {"id":"promap-destination","type":"symbol","source":"promap-destination",
           "layout":{"icon-image":"truck-finish","icon-anchor":"bottom","icon-size":["interpolate",["linear"],["zoom"],6,0.7,16,1.1],
                     "icon-allow-overlap":true,"icon-ignore-placement":true}},
          {"id":"search-target","type":"symbol","source":"search-target",
           "layout":{"icon-image":"truck-target","icon-size":["interpolate",["linear"],["zoom"],6,0.8,16,1.1],
                     "icon-allow-overlap":true,"icon-ignore-placement":true,
                     "text-field":["get","name"],"text-font":["Noto Sans Regular"],"text-size":13,"text-anchor":"top",
                     "text-offset":[0,1.5],"text-max-width":10,"text-optional":true},
           "paint":{"text-color":"#eef7f5","text-halo-color":"#06100e","text-halo-width":2}}
        ]
        """;
}
