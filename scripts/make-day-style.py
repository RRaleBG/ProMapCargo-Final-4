"""Builds wwwroot/styles/promap-day.json (light, daytime) from promap-dark3.json (M7).

Same layers, sources, icons and filters as the dark style; only the colours change, by the
kind of layer: light land and greens, light-blue water, white roads with grey casings, dark
labels on white halos, a darker green route. Run again after the dark style changes:
    python scripts/make-day-style.py
"""
import colorsys
import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DARK = ROOT / "wwwroot" / "styles" / "promap-dark3.json"
DAY = ROOT / "wwwroot" / "styles" / "promap-day.json"

FIXED = {
    "background": {"background-color": "#f2efe9"},
    "earth": {"fill-color": "#f2efe9"},
    "water": {"fill-color": "#aad3df"},
    "buildings": {"fill-color": "#ddd6cc"},
    "road-tunnel-overlay": {"line-color": "#f2efe9"},
    "road-bridge-casing": {"line-color": "#8f9a9e"},
    "route-main": {"line-color": "#0f8f63"},
    "route-main-casing": {"line-color": "#ffffff"},
    "route-alternative": {"line-color": "#b98a12"},
    "route-alternative-casing": {"line-color": "#ffffff"},
    "route-warning-point": {"circle-stroke-color": "#ffffff"},
}


def hex_to_rgb(value):
    value = value.lstrip("#")
    if len(value) == 3:
        value = "".join(c * 2 for c in value)
    return tuple(int(value[i:i + 2], 16) / 255 for i in (0, 2, 4))


def rgb_to_hex(rgb):
    return "#" + "".join(f"{max(0, min(255, round(c * 255))):02x}" for c in rgb)


def transform(color, layer_id, kind, prop):
    r, g, b = hex_to_rgb(color)
    h, l, s = colorsys.rgb_to_hls(r, g, b)
    if prop == "text-halo-color":
        return "#ffffff"
    if prop == "text-color":
        if layer_id.startswith("road-shield"):
            return "#ffffff"
        if "water" in layer_id:
            return "#2b6f8a"
        return "#24302f"
    if layer_id.startswith("road-shield"):
        return color
    if kind in ("fill", "fill-extrusion"):
        # Dark greens and greys -> light, a little less saturated, same hue.
        return rgb_to_hex(colorsys.hls_to_rgb(h, min(0.93, 0.98 - l * 0.55), s * 0.55))
    if kind == "line":
        if layer_id.endswith("-casing"):
            return "#9aa5a8"
        if layer_id.startswith(("water", "waterway")) or layer_id == "ferry-route":
            return "#7fb9cc"
        if layer_id.startswith("boundary"):
            return "#9a8fa8"
        if layer_id in ("road-motorway", "road-trunk", "road-primary", "road-construction") or (layer_id == "road-bridge" and s > 0.4):
            # Coloured main roads stay coloured, a little stronger on a light map.
            return rgb_to_hex(colorsys.hls_to_rgb(h, min(l, 0.68), min(1, s * 1.15)))
        if layer_id == "railway":
            return "#a9a9a9"
        return "#ffffff"
    return color


def walk(value, layer_id, kind, prop):
    if isinstance(value, str) and re.fullmatch(r"#[0-9a-fA-F]{3,6}", value):
        return transform(value, layer_id, kind, prop)
    if isinstance(value, list):
        return [walk(v, layer_id, kind, prop) for v in value]
    return value


style = json.loads(DARK.read_text(encoding="utf-8"))
style["name"] = "ProMap Day"
for layer in style["layers"]:
    paint = layer.get("paint") or {}
    for prop in list(paint):
        if "color" in prop:
            paint[prop] = walk(paint[prop], layer["id"], layer["type"], prop)
    for prop, value in FIXED.get(layer["id"], {}).items():
        if prop in paint:
            paint[prop] = value

DAY.write_text(json.dumps(style, ensure_ascii=False, indent=2), encoding="utf-8")
print(f"{DAY.relative_to(ROOT)}: {len(style['layers'])} layers")
