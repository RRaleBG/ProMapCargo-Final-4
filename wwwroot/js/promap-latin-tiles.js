/*
 * All map labels in Latin script. The map archives carry OSM's local names, so Serbian,
 * Macedonian, Bulgarian, Russian and Ukrainian places and streets come in Cyrillic and the
 * tiles have no Latin variant. Each vector tile is rewritten as it is read from the PMTiles
 * archive: only the string values of the tile's layers that contain Cyrillic are
 * transliterated (Serbian Latin), geometry and keys are copied byte for byte.
 *
 *   maplibregl.addProtocol("pmtiles", ProMapLatinTiles.handler(new pmtiles.Protocol()));
 */
(function () {
    "use strict";

    const MAP = {
        "а": "a", "б": "b", "в": "v", "г": "g", "д": "d", "ђ": "đ", "е": "e", "ж": "ž", "з": "z", "и": "i",
        "ј": "j", "к": "k", "л": "l", "љ": "lj", "м": "m", "н": "n", "њ": "nj", "о": "o", "п": "p", "р": "r",
        "с": "s", "т": "t", "ћ": "ć", "у": "u", "ф": "f", "х": "h", "ц": "c", "ч": "č", "џ": "dž", "ш": "š",
        // Macedonian, Bulgarian, Russian, Ukrainian, Belarusian letters.
        "ѓ": "gj", "ќ": "kj", "ѕ": "dz", "й": "j", "щ": "šč", "ъ": "", "ы": "y", "ь": "", "э": "e",
        "ю": "ju", "я": "ja", "ё": "jo", "є": "je", "і": "i", "ї": "ji", "ґ": "g", "ў": "u",
    };

    const CYRILLIC = /[Ѐ-ӿ]/;

    function toLatin(text) {
        if (!CYRILLIC.test(text)) return text;
        let out = "";
        for (let i = 0; i < text.length; i++) {
            const c = text[i];
            const lower = c.toLowerCase();
            const latin = MAP[lower];
            if (latin === undefined) {
                out += c;
            } else if (c === lower || latin.length === 0) {
                out += latin;
            } else {
                // Capital: "Љубљана" -> "Ljubljana", but "ЉУБЉАНА" -> "LJUBLJANA".
                const next = text[i + 1];
                const allCaps = next !== undefined && next !== next.toLowerCase();
                out += allCaps ? latin.toUpperCase() : latin[0].toUpperCase() + latin.slice(1);
            }
        }
        return out;
    }

    // ---- Minimal protobuf reading / writing (only what an MVT needs) ----

    function readVarint(bytes, pos) {
        let result = 0;
        let shift = 0;
        let b;
        do {
            b = bytes[pos++];
            result += (b & 0x7f) * Math.pow(2, shift);
            shift += 7;
        } while (b & 0x80);
        return [result, pos];
    }

    function varint(value) {
        const out = [];
        while (value > 0x7f) {
            out.push((value % 128) | 0x80);
            value = Math.floor(value / 128);
        }
        out.push(value);
        return out;
    }

    function skip(bytes, pos, wire) {
        switch (wire) {
            case 0: return readVarint(bytes, pos)[1];
            case 1: return pos + 8;
            case 2: { const [len, p] = readVarint(bytes, pos); return p + len; }
            case 5: return pos + 4;
            default: throw new Error("unsupported wire type " + wire);
        }
    }

    const encoder = new TextEncoder();
    const decoder = new TextDecoder();

    // Rewrites the fields of a message: changed(field, wire, payload) returns new payload bytes
    // for a length-delimited field, or null to keep the original bytes.
    function rewrite(bytes, changed) {
        const parts = [];
        let pos = 0;
        let start = 0;
        let touched = false;
        while (pos < bytes.length) {
            const fieldStart = pos;
            const [tag, afterTag] = readVarint(bytes, pos);
            const field = Math.floor(tag / 8);
            const wire = tag & 7;
            if (wire === 2) {
                const [len, dataStart] = readVarint(bytes, afterTag);
                const payload = bytes.subarray(dataStart, dataStart + len);
                const replacement = changed(field, payload);
                pos = dataStart + len;
                if (replacement) {
                    touched = true;
                    parts.push(bytes.subarray(start, fieldStart));
                    parts.push(new Uint8Array([...varint(tag), ...varint(replacement.length)]));
                    parts.push(replacement);
                    start = pos;
                }
            } else {
                pos = skip(bytes, afterTag, wire);
            }
        }
        if (!touched) return null;
        parts.push(bytes.subarray(start));
        const total = parts.reduce((n, p) => n + p.length, 0);
        const out = new Uint8Array(total);
        let offset = 0;
        for (const p of parts) { out.set(p, offset); offset += p.length; }
        return out;
    }

    // Value { string_value = 1 }, Layer { values = 4 }, Tile { layers = 3 }
    function latinValue(field, payload) {
        if (field !== 1) return null;
        const text = decoder.decode(payload);
        const latin = toLatin(text);
        return latin === text ? null : encoder.encode(latin);
    }

    function latinLayer(field, payload) {
        return field === 4 ? rewrite(payload, latinValue) : null;
    }

    function latinTile(bytes) {
        try {
            return rewrite(bytes, (field, payload) => (field === 3 ? rewrite(payload, latinLayer) : null)) ?? bytes;
        } catch (error) {
            console.warn("[ProMap] tile left as it is:", error);
            return bytes;
        }
    }

    /** MapLibre protocol handler (callback API of MapLibre 3) on top of a pmtiles.Protocol. */
    function handler(protocol) {
        return (params, callback) => {
            const controller = new AbortController();
            protocol.tilev4(params, controller)
                .then((result) => {
                    const data = params.type === "json" || !(result.data instanceof Uint8Array)
                        ? result.data
                        : latinTile(result.data);
                    callback(undefined, data, result.cacheControl || "", result.expires || "");
                })
                .catch((error) => callback(error));
            return { cancel: () => controller.abort() };
        };
    }

    window.ProMapLatinTiles = { handler, toLatin, latinTile };
})();
