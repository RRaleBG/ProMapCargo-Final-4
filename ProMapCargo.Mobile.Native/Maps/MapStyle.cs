using System.Text.Json;
using System.Text.Json.Nodes;

namespace ProMapCargo.Mobile.Maps;

/// <summary>The web map's style (wwwroot/styles, the same files) made ready for MapLibre Native.</summary>
public static class MapStyle
{
    public const string TurnSource = "promap-turn";
    public const string DestinationSource = "promap-destination";
    public const string BanSource = "promap-truck-bans";
    public const string FleetSource = "promap-fleet";
    public const string FleetLayer = "promap-fleet-dot";
    public const string EmptyCollection = """{"type":"FeatureCollection","features":[]}""";

    /// <param name="webStyle">The style file of the web map.</param>
    /// <param name="tilesUrl">Where the map archive is: "file:///…" (installed region) or the server's http address.</param>
    /// <param name="glyphsUrl">Folder of the label fonts (Tools/native-map/build-assets.mjs), ending with a slash.</param>
    /// <param name="zoomShift">
    /// MapLibre Native draws here in physical pixels while the style counts in CSS pixels, so
    /// the same view has a zoom higher by log2(density); every zoom in the style moves with it.
    /// </param>
    public static string Build(string webStyle, string tilesUrl, string glyphsUrl, double zoomShift)
    {
        var style = JsonNode.Parse(webStyle)!.AsObject();
        style["glyphs"] = glyphsUrl + "{fontstack}/{range}.pbf";
        style["sprite"] = "asset://map/sprite";

        var sources = style["sources"]!.AsObject();
        sources["openmaptiles"]!["url"] = "pmtiles://" + tilesUrl;
        foreach (var name in new[] { TurnSource, DestinationSource, BanSource, FleetSource })
        {
            sources[name] = new JsonObject { ["type"] = "geojson", ["data"] = JsonNode.Parse(EmptyCollection) };
        }

        var layers = style["layers"]!.AsArray();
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

            if (layer["layout"]?["text-font"] is JsonArray fonts)
            {
                var italic = fonts[0]!.GetValue<string>().Contains("Italic", StringComparison.Ordinal);
                layer["layout"]!["text-font"] = new JsonArray(italic ? "italic" : "regular");
            }
        }

        // Bans lie under the labels and the route; the rest on top of everything.
        var firstOverlay = layers.TakeWhile(node =>
            node!["type"]!.GetValue<string>() != "symbol" &&
            !node["id"]!.GetValue<string>().StartsWith("route", StringComparison.Ordinal)).Count();
        foreach (var layer in JsonNode.Parse(BanLayers)!.AsArray().Reverse().ToList())
        {
            layers.Insert(firstOverlay, layer!.DeepClone());
        }

        foreach (var layer in JsonNode.Parse(TopLayers)!.AsArray().ToList())
        {
            layers.Add(layer!.DeepClone());
        }

        return style.ToJsonString();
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

    private const string TopLayers = """
        [
          {"id":"promap-destination","type":"circle","source":"promap-destination",
           "paint":{"circle-radius":9,"circle-color":"#ef4444","circle-stroke-color":"#ffffff","circle-stroke-width":3}},
          {"id":"promap-turn","type":"symbol","source":"promap-turn",
           "layout":{"icon-image":["get","icon"],"icon-rotate":["get","bearing"],
                     "icon-rotation-alignment":"map","icon-pitch-alignment":"map",
                     "icon-allow-overlap":true,"icon-ignore-placement":true}},
          {"id":"promap-fleet-ring","type":"circle","source":"promap-fleet",
           "paint":{"circle-radius":11,"circle-color":"#ffffff","circle-opacity":0.65}},
          {"id":"promap-fleet-dot","type":"circle","source":"promap-fleet",
           "paint":{"circle-radius":7,"circle-color":["get","color"],"circle-stroke-color":"#0b1512","circle-stroke-width":2}},
          {"id":"promap-fleet-label","type":"symbol","source":"promap-fleet",
           "layout":{"text-field":["get","label"],"text-font":["regular"],"text-size":12,"text-anchor":"left",
                     "text-offset":[1.2,0],"text-allow-overlap":true,"text-ignore-placement":true},
           "paint":{"text-color":"#e2e8f0","text-halo-color":"#0b1512","text-halo-width":2}}
        ]
        """;
}
