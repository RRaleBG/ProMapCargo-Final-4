/*
 * Truck driving bans on the navigation map (web and the app's WebView).
 *
 * Countries with a ban in force now or starting in the next 24 hours get a red dashed
 * border; a ban in force adds a light red fill (stronger when nationwide). Bans come from /api/truck-bans (approved on /truck-bans), their
 * local times are evaluated in each country's time zone, and a ban only counts for a truck
 * heavier than the country's limit (#navWeight). Re-evaluated every minute, reloaded
 * every 30 minutes. Clicking a painted country shows the time window and affected roads.
 */
(function () {
    "use strict";

    const COUNTRIES_URL = "/data/truck-ban-countries.geojson";
    const BANS_URL = "/api/truck-bans";
    const SOURCE = "promap-truck-bans";
    const FILL = "promap-truck-bans-fill";
    const LINE = "promap-truck-bans-line";
    const RED = "#7f1d1d";
    const RED_LINE = "#dc2626";

    const state = { map: null, countries: null, calendar: null, popup: null };

    function truckWeightT() {
        const value = parseFloat(document.getElementById("navWeight")?.value ?? "");
        return Number.isFinite(value) && value > 0 ? value : 40;
    }

    // Date ("YYYY-MM-DD") and minute of the day of a moment in a time zone.
    function localParts(moment, timeZone) {
        const parts = Object.fromEntries(
            new Intl.DateTimeFormat("en-CA", {
                timeZone,
                year: "numeric",
                month: "2-digit",
                day: "2-digit",
                hour: "2-digit",
                minute: "2-digit",
                hourCycle: "h23",
            })
                .formatToParts(moment)
                .map((p) => [p.type, p.value]),
        );
        return { date: `${parts.year}-${parts.month}-${parts.day}`, minute: Number(parts.hour) * 60 + Number(parts.minute) };
    }

    function minutes(clock) {
        const [h, m] = clock.split(":").map(Number);
        return h * 60 + m;
    }

    // Bans in force now for this truck, grouped by country code.
    function activeBans(now = new Date()) {
        const result = new Map();
        if (!state.calendar) return result;
        const weight = truckWeightT();
        const countries = new Map(state.calendar.countries.map((c) => [c.countryCode, c]));
        for (const ban of state.calendar.bans) {
            const country = countries.get(ban.countryCode);
            if (!country) continue;
            if (country.minWeightT != null && weight <= country.minWeightT) continue;
            const local = localParts(now, country.timeZone);
            if (local.date !== ban.date) continue;
            if (local.minute < minutes(ban.start) || local.minute >= minutes(ban.end)) continue;
            const list = result.get(ban.countryCode) ?? [];
            list.push(ban);
            result.set(ban.countryCode, list);
        }
        return result;
    }

    // Bans starting within the next 24 hours (not yet in force), by country, with the first start.
    function upcomingBans(now = new Date()) {
        const result = new Map();
        for (let minutes = 15; minutes <= 24 * 60; minutes += 15) {
            const at = new Date(now.getTime() + minutes * 60000);
            for (const [code, bans] of activeBans(at)) {
                if (!result.has(code)) result.set(code, { at, bans });
            }
        }
        return result;
    }

    function clock(date, timeZone) {
        return new Intl.DateTimeFormat("sr-Latn-RS", { timeZone, weekday: "short", hour: "2-digit", minute: "2-digit", hourCycle: "h23" }).format(date);
    }

    // Every country with a ban now or in the next 24 hours gets the red dashed border; a ban in
    // force also gets a light red fill and a thicker line (nationwide stronger than regional).
    function render() {
        renderCountries();
        renderRouteBanner();
    }

    function renderCountries() {
        const map = state.map;
        const source = map?.getSource(SOURCE);
        if (!source || !state.countries || !state.calendar) return;
        const active = activeBans();
        const soon = upcomingBans();
        const zones = new Map(state.calendar.countries.map((c) => [c.countryCode, c.timeZone]));
        const features = state.countries.features
            .filter((f) => active.has(f.properties.code) || soon.has(f.properties.code))
            .map((f) => {
                const code = f.properties.code;
                const now = active.get(code);
                const later = soon.get(code);
                const bans = now ?? later.bans;
                return {
                    ...f,
                    properties: {
                        ...f.properties,
                        status: now ? "active" : "soon",
                        // Nationwide when any ban covers the whole country.
                        nationwide: bans.some((b) => !b.regional),
                        summary: (now ? "U toku: " : `Počinje ${clock(later.at, zones.get(code) ?? "Europe/Belgrade")}: `) +
                            bans.map((b) => `${b.start}–${b.end}${b.regional ? " (deo puteva)" : ""}`).join(", "),
                        info: bans.map((b) => b.info).filter(Boolean).join("\n\n"),
                    },
                };
            });
        source.setData({ type: "FeatureCollection", features });
    }

    // Below the labels and the route, above the base map.
    function firstOverlayLayerId(map) {
        const layer = map.getStyle().layers.find((l) => l.type === "symbol" || l.id.startsWith("route"));
        return layer?.id;
    }

    function addLayers(map) {
        if (map.getSource(SOURCE)) return;
        map.addSource(SOURCE, { type: "geojson", data: { type: "FeatureCollection", features: [] } });
        const before = firstOverlayLayerId(map);
        // Every country with a ban in force: only a red dashed border, the map stays readable.
        // The fill is invisible but still catches the tap that opens the ban details.
        const isActive = ["==", ["get", "status"], "active"];
        map.addLayer({
            id: FILL,
            type: "fill",
            source: SOURCE,
            // Transparent for upcoming bans: it still catches the tap that opens the details.
            paint: {
                "fill-color": RED,
                "fill-opacity": ["case", isActive, ["case", ["to-boolean", ["get", "nationwide"]], 0.16, 0.08], 0],
            },
        }, before);
        map.addLayer({
            id: LINE,
            type: "line",
            source: SOURCE,
            paint: {
                "line-color": RED_LINE,
                "line-width": ["case", isActive, 3, 2],
                "line-opacity": ["case", isActive, 1, 0.8],
                "line-dasharray": [3, 2],
            },
        }, before);

        map.on("click", FILL, (event) => {
            const p = event.features?.[0]?.properties;
            if (!p || !window.maplibregl) return;
            state.popup?.remove();
            const kind = p.nationwide === true || p.nationwide === "true" ? "Zabrana vožnje kamiona" : "Delimična zabrana vožnje";
            const title = p.status === "active" ? kind : `${kind} (uskoro)`;
            const box = document.createElement("div");
            box.style.maxWidth = "260px";
            // Name and summary come from truckban.eu: text only, never HTML.
            const head = document.createElement("strong");
            head.textContent = `${title}: ${p.name ?? ""}`;
            const summary = document.createElement("div");
            summary.textContent = `${p.summary ?? ""} (lokalno vreme)`;
            box.append(head, summary);
            if (p.info) {
                const info = document.createElement("div");
                info.style.cssText = "margin-top:6px;white-space:pre-line;font-size:12px;opacity:.85";
                info.textContent = p.info;
                box.appendChild(info);
            }
            state.popup = new window.maplibregl.Popup({ closeButton: true }).setLngLat(event.lngLat).setDOMContent(box).addTo(map);
        });
    }

    async function loadCalendar() {
        try {
            const response = await fetch(BANS_URL, { cache: "no-store" });
            if (response.ok) state.calendar = await response.json();
        } catch {
            // Offline: keep the last calendar (the app serves its cached copy).
        }
        render();
    }

    async function attach(map) {
        state.map = map;
        try {
            const response = await fetch(COUNTRIES_URL);
            state.countries = await response.json();
        } catch (error) {
            console.warn("[ProMap TruckBans] country borders not loaded", error);
            return;
        }

        const ready = () => {
            addLayers(map);
            loadCalendar();
        };
        if (map.isStyleLoaded()) ready();
        else map.once("load", ready);

        // The style can be reloaded (theme, retry): put the layers back.
        map.on("styledata", () => {
            if (!map.getSource(SOURCE) && map.isStyleLoaded()) {
                addLayers(map);
                render();
            }
        });

        setInterval(render, 60 * 1000);
        setInterval(loadCalendar, 30 * 60 * 1000);
        document.getElementById("navWeight")?.addEventListener("change", render);
    }

    // ---- Bans on the route: where the truck will be, at the time it will be there ----

    const route = { coordinates: null, durationSeconds: 0, departure: null, showBanner: true };
    const SAMPLE_METERS = 2000;

    function metersBetween(a, b) {
        const lat = ((a[1] + b[1]) / 2) * Math.PI / 180;
        const dx = (b[0] - a[0]) * 111320 * Math.cos(lat);
        const dy = (b[1] - a[1]) * 110540;
        return Math.sqrt(dx * dx + dy * dy);
    }

    function insideRing(point, ring) {
        let inside = false;
        for (let i = 0, j = ring.length - 1; i < ring.length; j = i++) {
            const [xi, yi] = ring[i];
            const [xj, yj] = ring[j];
            if ((yi > point[1]) !== (yj > point[1]) && point[0] < ((xj - xi) * (point[1] - yi)) / (yj - yi) + xi) {
                inside = !inside;
            }
        }
        return inside;
    }

    function insidePolygon(point, rings) {
        return insideRing(point, rings[0]) && !rings.slice(1).some((hole) => insideRing(point, hole));
    }

    function countryAt(point) {
        for (const feature of state.countries?.features ?? []) {
            const g = feature.geometry;
            const polygons = g?.type === "Polygon" ? [g.coordinates] : g?.type === "MultiPolygon" ? g.coordinates : [];
            if (polygons.some((rings) => insidePolygon(point, rings))) return feature.properties;
        }
        return null;
    }

    /**
     * Countries the route enters while a ban is in force there (for this truck), with the
     * estimated local time. The time along the route is spread by distance over the route's
     * duration from the departure. Null while the borders or the calendar are not loaded.
     */
    function routeConflicts() {
        if (!state.countries || !state.calendar || !route.coordinates || route.coordinates.length < 2) return null;
        const coords = route.coordinates;
        const total = coords.slice(1).reduce((sum, point, i) => sum + metersBetween(coords[i], point), 0);
        if (!(total > 0)) return [];

        const conflicts = new Map();
        let travelled = 0;
        let nextSample = 0;
        let lastCode = null;
        for (let i = 0; i < coords.length; i++) {
            if (i > 0) travelled += metersBetween(coords[i - 1], coords[i]);
            if (travelled < nextSample && i !== coords.length - 1) continue;
            nextSample = travelled + SAMPLE_METERS;

            const country = countryAt(coords[i]);
            const code = country?.code ?? null;
            if (!code || conflicts.has(code)) {
                lastCode = code;
                continue;
            }

            const at = new Date(route.departure.getTime() + (route.durationSeconds * 1000 * travelled) / total);
            const bans = activeBans(at).get(code);
            if (bans) {
                const zone = state.calendar.countries.find((c) => c.countryCode === code);
                conflicts.set(code, {
                    code,
                    name: zone?.nameSr ?? country.name ?? code,
                    at,
                    clock: clock(at, zone?.timeZone ?? "Europe/Belgrade"),
                    bans,
                    // Crossed while already inside means the ban starts on the way through.
                    enteredHere: lastCode !== code,
                });
            }
            lastCode = code;
        }
        return [...conflicts.values()];
    }

    /** One line per country for the driver, "" when the route is clear, null when unknown yet. */
    function routeWarning() {
        const conflicts = routeConflicts();
        if (conflicts === null) return null;
        return conflicts
            .map((c) => `${c.name}: zabrana ${c.bans.map((b) => `${b.start}–${b.end}${b.regional ? " (deo puteva)" : ""}`).join(", ")}, ruta tamo oko ${c.clock}`)
            .join("\n");
    }

    function renderRouteBanner() {
        const host = state.map?.getContainer?.();
        if (!host) return;
        let banner = host.querySelector(".promap-route-ban");
        const text = route.showBanner ? routeWarning() : null;
        if (!text) {
            banner?.remove();
            return;
        }
        if (!banner) {
            banner = document.createElement("div");
            banner.className = "promap-route-ban";
            banner.setAttribute("role", "alert");
            banner.style.cssText = "position:absolute;top:12px;left:50%;transform:translateX(-50%);z-index:5;max-width:min(560px,90%);" +
                "background:#1f0a0a;border:1px solid #dc2626;color:#fecaca;border-radius:10px;padding:8px 12px;font-size:13px;" +
                "line-height:1.4;white-space:pre-line;box-shadow:0 6px 18px rgba(0,0,0,.45)";
            host.appendChild(banner);
        }
        banner.textContent = "Zabrana vožnje kamiona na ruti (lokalno vreme):\n" + text;
    }

    /** The drawn route; checked again when the calendar reloads and every minute. */
    function setRoute(coordinates, durationSeconds, options = {}) {
        route.coordinates = Array.isArray(coordinates) && coordinates.length > 1 ? coordinates : null;
        route.durationSeconds = Number(durationSeconds) || 0;
        route.departure = options.departure instanceof Date ? options.departure : new Date();
        route.showBanner = options.showBanner !== false;
        renderRouteBanner();
    }

    window.addEventListener("promap:navigation-map-ready", (event) => {
        const map = event.detail?.map;
        if (map) attach(map);
    });

    window.ProMapTruckBans = { activeBans, render, setRoute, routeConflicts, routeWarning };
})();
