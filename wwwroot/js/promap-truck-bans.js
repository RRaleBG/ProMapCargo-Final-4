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
            box.innerHTML = `<strong>${title}: ${p.name}</strong><div>${p.summary} (lokalno vreme)</div>`;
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

    window.addEventListener("promap:navigation-map-ready", (event) => {
        const map = event.detail?.map;
        if (map) attach(map);
    });

    window.ProMapTruckBans = { activeBans, render };
})();
