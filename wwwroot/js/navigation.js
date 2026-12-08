"use strict";

window.ProMap = window.ProMap || {};

(() => {
    if (window.__promapNavigationInitialized) {
        return;
    }

    const root = document.querySelector('[data-module="navigation"]');

    if (!root) {
        return;
    }

    window.__promapNavigationInitialized = true;

    const $ = (id) => document.getElementById(id);

    // ============================================================
    // STATE
    // ============================================================

    const state = {
        map: null,

        start: null,
        destination: null,

        startMarker: null,
        destinationMarker: null,
        gpsMarker: null,

        routeLayers: [],
        routeResponse: null,
        lastRoutingErrorDiagnostics: null,
        selectedRouteIndex: 0,

        routeCoordinates: [],
        routeCumulativeDistances: [],

        maneuvers: [],
        maneuverIndex: 0,
        routeProgressMeters: 0,

        liveFollow: true,
        profile: "truck",
        picking: null,
        lastHeading: null,

        geocodeTimers: {
            start: null,
            end: null,
        },
        geocodeRequests: {
            start: 0,
            end: 0,
        },

        routing: false,
        live: false,
        lastRerouteAt: 0,

        embeddedMode:
            new URLSearchParams(window.location.search).get("embedded") === "1" ||
            new URLSearchParams(window.location.search).get("mobile") === "1",

        pendingMobilePayload: null,
        mobileMode: false,

        localMap: {
            host: null,
            map: null,
            layer: null,
            loading: null,
            ready: false,
            failed: false,
            visible: false,
            lastError: null,
            archive: null,
            syncFrame: 0,
            lastSyncZoom: null,
            lastSyncCenter: null,
            enhancements: null,
        },
    };

    // ============================================================
    // CONSTANTS
    // ============================================================

    const DEFAULTS = {
        start: {
            latitude: 44.8178,
            longitude: 20.4573,
            label: "Beograd, Srbija",
        },

        destination: {
            latitude: 45.2551,
            longitude: 19.8335,
            label: "Novi Sad, Srbija",
        },
    };

    const PRESETS = {
        "40t": {
            weight: 40,
            height: 4.0,
            width: 2.55,
            length: 16.5,
            axleLoad: 10,
            axles: 5,
            maxSpeed: 90,
        },

        "12t": {
            weight: 12,
            height: 3.8,
            width: 2.55,
            length: 12.0,
            axleLoad: 8,
            axles: 3,
            maxSpeed: 90,
        },

        "7.5t": {
            weight: 7.5,
            height: 3.5,
            width: 2.5,
            length: 9.0,
            axleLoad: 7,
            axles: 2,
            maxSpeed: 90,
        },

        "3.5t": {
            weight: 3.5,
            height: 3.2,
            width: 2.2,
            length: 7.0,
            axleLoad: 4,
            axles: 2,
            maxSpeed: 90,
        },
    };

    const LOCAL_MAPLIBRE_JS = "/lib/maplibre-gl/dist/maplibre-gl.js";

    const LOCAL_MAPLIBRE_CSS = "/lib/maplibre-gl/dist/maplibre-gl.css";

    const LOCAL_PMTILES_JS = "/lib/pmtiles/dist/pmtiles.js";

    const LOCAL_MAP_STYLE = "/styles/promap-dark3.json?v=20261130-promap-dark-v20";

    // Day or night map (M7): ?theme=day|night|auto from the phone's setting, else the choice kept
    // in this browser; "auto" is the day style from 7 to 19 h. Both style files are named here so
    // the phone's offline copy of the page keeps both.
    const LOCAL_DAY_MAP_STYLE = "/styles/promap-day.json?v=20261208-promap-day-v1";

    function chosenMapStyle() {
        let theme = "night";
        try {
            theme = new URLSearchParams(window.location.search).get("theme") || window.localStorage.getItem("promap.mapTheme") || "night";
        } catch {
            // no storage (private mode): night
        }

        const hour = new Date().getHours();
        const day = theme === "day" || (theme === "auto" && hour >= 7 && hour < 19);
        document.documentElement.dataset.mapTheme = day ? "day" : "night";
        return day ? LOCAL_DAY_MAP_STYLE : LOCAL_MAP_STYLE;
    }

    const LOCAL_MAPLIBRE_CSS_ID = "promap-local-maplibre-css";

    const PROMAP_PMTILES_ENDPOINT = "/maps/europe.pmtiles";

    function toBoolean(value, fallback = false) {
        if (typeof value === "boolean") {
            return value;
        }

        if (typeof value === "string") {
            const normalized = value.trim().toLowerCase();

            if (normalized === "true" || normalized === "1") {
                return true;
            }

            if (normalized === "false" || normalized === "0") {
                return false;
            }
        }

        return fallback;
    }

    function buildMobileRouteResponse(payload) {
        const routePoints = Array.isArray(payload?.route)
            ? payload.route.map(normalizePoint).filter(Boolean)
            : [];

        if (routePoints.length < 2) {
            return null;
        }

        const coordinates = routePoints.map((point) => [point.longitude, point.latitude]);

        const maneuvers = Array.isArray(payload?.maneuvers)
            ? payload.maneuvers
                .map((item) => {
                    const point = normalizePoint(item);

                    if (!point) {
                        return null;
                    }

                    return {
                        type: item.type || "continue",
                        modifier: item.modifier || null,
                        instruction: item.instruction || "Nastavi pravo",
                        distanceMeters: Number(item.distanceMeters) || 0,
                        latitude: point.latitude,
                        longitude: point.longitude,
                    };
                })
                .filter(Boolean)
            : [];

        return {
            engine: "PostGIS",
            usedFallback: false,
            selectedRouteIndex: 0,
            maneuvers,
            violations: [],
            routes: [
                {
                    id: "mobile-live",
                    distance: Number(payload?.distanceMeters) || 0,
                    duration: Number(payload?.durationSeconds) || 0,
                    geometry: {
                        type: "LineString",
                        coordinates,
                    },
                    analysis: {
                        restricted: Number(payload?.restrictionCount) > 0,
                        violations: [],
                    },
                },
            ],
        };
    }

    function applyPendingMobilePayload() {
        const payload = state.pendingMobilePayload;

        if (!payload || typeof payload !== "object") {
            return false;
        }

        const start = normalizePoint(payload.start);
        const destination = normalizePoint(payload.destination);
        const current = normalizePoint(payload.current);

        // Set before the markers are created: mobile markers are icon-only.
        state.mobileMode = toBoolean(payload.mobile, false);

        if (start && !state.mobileMode) {
            setStart(start);
        } else if (state.mobileMode) {
            // The truck marker shows where the driver is; no separate start pin.
            state.startMarker?.remove();
            state.startMarker = null;
        }

        if (destination && !samePoint(destination, state.destination)) {
            setDestination(destination);
        }

        // The app reset the route ("Reset" button): no destination and no route any more.
        if (state.mobileMode && !destination && !buildMobileRouteResponse(payload) && (state.destination || state.routeResponse)) {
            state.destinationMarker?.remove();
            state.destinationMarker = null;
            state.destination = null;
            state.mobileRouteSignature = null;
            clearRouteResult();
        }

        if (state.mobileMode) {
            state.live = true;
            // Follow is switched on once; afterwards the driver's pan pauses it
            // and window.proMapMobile.recenter() resumes it.
            if (!state.mobileCameraStarted) {
                state.liveFollow = payload.follow !== false;
                attachMobileCameraGestures();
            }
            state.lastRerouteAt = 0;

            setHidden("startLiveNavigation", true);
            setHidden("stopLiveNavigation", true);
            setGpsStatus("ON", "ready");
            setText("liveChip", "GPS ON");
        }

        if (current && state.map) {
            updateGpsMarker({
                latitude: current.latitude,
                longitude: current.longitude,
                accuracy: Number(payload?.current?.accuracy) || undefined,
                speed: Number(payload?.speedKph) / 3.6 || undefined,
                heading: Number(payload?.heading),
                timestamp: Date.now(),
            });
        }

        if (state.localMap?.enhancements?.setRoute) {
            const response = buildMobileRouteResponse(payload);
            const signature = routeSignature(payload);

            // The app pushes its state on every GPS fix; redraw only when the route
            // itself changed, otherwise the map jumps on every update.
            if (response && (!state.mobileMode || signature !== state.mobileRouteSignature)) {
                state.mobileRouteSignature = signature;
                renderRouteResponse(response);
                // In the app the camera follows the driver instead of showing the whole route.
                selectRoute(0, !state.mobileMode || !state.currentPosition);
                // A new route starts guidance: back to the driving camera.
                if (state.mobileMode && state.mobileCameraStarted) {
                    state.currentPosition = state.currentPosition || current;
                    resumeMobileFollow();
                }
            }
        }

        if (state.mobileMode) {
            // The app sends maneuvers only when the route changes; keep the last list.
            if (Array.isArray(payload.maneuvers)) {
                state.mobileManeuvers = payload.maneuvers;
            }
            const maneuvers = state.mobileManeuvers || [];
            const nextIndex = Number(payload.nextManeuverIndex);
            state.mobileNextManeuver =
                Number.isInteger(nextIndex) ? maneuvers[nextIndex] : maneuvers[1] ?? maneuvers[0];
            updateMobileManeuverMarker(state.mobileNextManeuver);

            if (current && state.liveFollow) {
                followMobilePosition(
                    {
                        latitude: current.latitude,
                        longitude: current.longitude,
                        heading: Number(payload.heading),
                    },
                    !state.mobileCameraStarted,
                );
                state.mobileCameraStarted = true;
            }
        }

        state.pendingMobilePayload = null;

        return true;
    }

    function ensureMobileBridge() {
        window.proMapMobile = window.proMapMobile || {};

        window.proMapMobile.applyState = (payload) => {
            state.pendingMobilePayload = payload || {};
            state.mobileMode = toBoolean(payload?.mobile, state.mobileMode);
            state.mobileSpeedKph = Number(payload?.speedKph) || 0;

            const current = normalizePoint(payload?.current);

            if (current) {
                updateGpsMarker({
                    latitude: current.latitude,
                    longitude: current.longitude,
                    accuracy: Number(payload?.current?.accuracy) || undefined,
                    speed: Number(payload?.current?.speed) || undefined,
                    timestamp: Date.now(),
                });

                state.currentPosition = {
                    latitude: current.latitude,
                    longitude: current.longitude,
                };
            }

            if (state.localMap?.enhancements?.setRoute) {
                applyPendingMobilePayload();
            }

            return true;
        };

        window.proMapMobile.updateLocation = (payload) => {
            const current = normalizePoint(payload);

            if (!current) {
                return false;
            }

            state.currentPosition = {
                latitude: current.latitude,
                longitude: current.longitude,
            };

            updateGpsMarker({
                latitude: current.latitude,
                longitude: current.longitude,
                accuracy: Number(payload?.accuracy) || undefined,
                speed: Number(payload?.speed) || undefined,
                timestamp: Date.now(),
            });

            return true;
        };
    }

    // ============================================================
    // GENERIC HELPERS
    // ============================================================

    function setText(id, value) {
        const element = $(id);

        if (element) {
            element.textContent = value ?? "";
        }
    }

    function setHidden(id, hidden) {
        const element = $(id);

        if (element) {
            element.hidden = Boolean(hidden);
        }
    }

    function numberValue(id, fallback) {
        const element = $(id);

        if (!element) {
            return fallback;
        }

        const value = Number.parseFloat(element.value);

        return Number.isFinite(value) ? value : fallback;
    }

    function escapeHtml(value) {
        return String(value ?? "")
            .replaceAll("&", "&amp;")
            .replaceAll("<", "&lt;")
            .replaceAll(">", "&gt;")
            .replaceAll('"', "&quot;")
            .replaceAll("'", "&#039;");
    }

    function showError(message) {
        const element = $("navError");

        if (!element) {
            return;
        }

        element.textContent = message || "";
        element.hidden = !message;
    }

    function buildRoutingErrorMessage(error) {
        const payload = error?.payload || {};
        const postGisReason = payload?.postGisFailureReason || payload?.postGisDiagnostics?.failureReason;
        const details = payload?.details || error?.message;

        if (postGisReason && details) {
            return `${postGisReason} OSRM fallback nije dostupan: ${details}`;
        }

        if (postGisReason) {
            return postGisReason;
        }

        if (payload?.message && details && payload.message !== details) {
            return `${payload.message} ${details}`;
        }

        return payload?.message || details || "Došlo je do greške prilikom računanja rute.";
    }

    function setGpsStatus(text, kind = "") {
        const element = $("gpsStatus");

        if (!element) {
            return;
        }

        element.textContent = text;
        element.classList.remove("ready", "warning", "danger");

        if (kind) {
            element.classList.add(kind);
        }

        setText("navKpiGps", text || "Standby");
    }

    function setEngine(engine, usedFallback = false) {
        const normalized = String(engine || "PostGIS");

        const summary = usedFallback ? `${normalized} · FALLBACK` : normalized;

        setText("engineHeader", normalized.toUpperCase());
        setText("summaryEngine", summary);
        setText("diagnosticEngine", normalized);
        setText("diagnosticFallback", usedFallback ? "DA" : "NE");
        setText("navKpiEngine", usedFallback ? "Fallback" : normalized);

        const badge = $("engineBadge");

        if (badge) {
            badge.classList.remove("error");
            badge.classList.add("ready");

            badge.innerHTML = `<span></span > ${escapeHtml(
                summary.toUpperCase(),
            )} `;
        }
    }

    function setRoutingUi(routing) {
        state.routing = Boolean(routing);

        const button = $("calcRoute");

        if (!button) {
            return;
        }

        button.disabled = state.routing;

        const label = button.querySelector("strong");

        if (label) {
            label.textContent = state.routing
                ? "Računam rutu…"
                : state.profile === "truck"
                    ? "Izračunaj truck rutu"
                    : "Izračunaj auto rutu";
        }
    }

    // ============================================================
    // FORMATTING
    // ============================================================

    function formatDistance(meters) {
        const value = Number(meters);

        if (!Number.isFinite(value)) {
            return "—";
        }

        if (
            window.ProMap.Maneuvers &&
            typeof window.ProMap.Maneuvers.formatDistance === "function"
        ) {
            return window.ProMap.Maneuvers.formatDistance(value);
        }

        if (value >= 1000) {
            return `${(value / 1000).toFixed(value >= 10000 ? 0 : 1)} km`;
        }

        return `${Math.round(value)} m`;
    }

    function formatDuration(seconds) {
        const value = Number(seconds);

        if (!Number.isFinite(value)) {
            return "—";
        }

        if (
            window.ProMap.Maneuvers &&
            typeof window.ProMap.Maneuvers.formatDuration === "function"
        ) {
            return window.ProMap.Maneuvers.formatDuration(value);
        }

        const minutes = Math.max(0, Math.round(value / 60));

        const hours = Math.floor(minutes / 60);

        const remainder = minutes % 60;

        return hours > 0
            ? `${hours} h ${String(remainder).padStart(2, "0")} min`
            : `${minutes} min`;
    }

    function formatEta(value, durationSeconds = null) {
        let date = null;

        if (value) {
            date = new Date(value);
        } else if (Number.isFinite(Number(durationSeconds))) {
            date = new Date(Date.now() + Number(durationSeconds) * 1000);
        }

        if (!date || Number.isNaN(date.getTime())) {
            return "—";
        }

        return new Intl.DateTimeFormat("sr-RS", {
            hour: "2-digit",
            minute: "2-digit",
        }).format(date);
    }

    // ============================================================
    // GEO
    // ============================================================

    function normalizePoint(point) {
        if (!point) {
            return null;
        }

        const latitude = Number(point.latitude ?? point.lat ?? point.Lat);

        const longitude = Number(point.longitude ?? point.lon ?? point.Lon);

        if (
            !Number.isFinite(latitude) ||
            !Number.isFinite(longitude) ||
            latitude < -90 ||
            latitude > 90 ||
            longitude < -180 ||
            longitude > 180
        ) {
            return null;
        }

        return {
            latitude,
            longitude,
            label:
                point.label ??
                point.displayName ??
                point.display_name ??
                point.name ??
                "",
        };
    }

    function parseCoordinateText(value) {
        const text = String(value || "").trim();

        const match = text.match(
            /^\s*(-?\d+(?:[.,]\d+)?)\s*[,;]\s*(-?\d+(?:[.,]\d+)?)\s*$/,
        );

        if (!match) {
            return null;
        }

        return normalizePoint({
            latitude: Number(match[1].replace(",", ".")),

            longitude: Number(match[2].replace(",", ".")),
        });
    }

    function geometryToLatLngs(geometry) {
        if (!geometry) {
            console.debug("[GEOMETRY] No geometry provided");
            return [];
        }

        let value = geometry;

        if (typeof value === "string") {
            try {
                value = JSON.parse(value);
                console.debug("[GEOMETRY] Parsed geometry from string");
            } catch {
                console.error("[GEOMETRY] Failed to parse geometry string");
                return [];
            }
        }

        if (Array.isArray(value)) {
            const result = value
                .filter((point) => Array.isArray(point) && point.length >= 2)
                .map((point) => [Number(point[1]), Number(point[0])])
                .filter(
                    (point) => Number.isFinite(point[0]) && Number.isFinite(point[1]),
                );
            console.debug(`[GEOMETRY] Array geometry: converted ${value.length} → ${result.length} points`);
            if (result.length > 0) {
                console.debug(`[GEOMETRY] First point (array): [${result[0][0].toFixed(6)}, ${result[0][1].toFixed(6)}]`);
                console.debug(`[GEOMETRY] Last point (array): [${result[result.length - 1][0].toFixed(6)}, ${result[result.length - 1][1].toFixed(6)}]`);
            }
            return result;
        }

        if (value?.type === "Feature") {
            value = value.geometry;
            console.debug("[GEOMETRY] Extracted geometry from Feature");
        }

        if (!value || !value.type || !Array.isArray(value.coordinates)) {
            console.warn("[GEOMETRY] Invalid geometry: missing type or coordinates");
            return [];
        }

        if (value.type === "LineString") {
            const result = value.coordinates
                .filter((point) => Array.isArray(point) && point.length >= 2)
                .map((point) => [Number(point[1]), Number(point[0])])
                .filter(
                    (point) => Number.isFinite(point[0]) && Number.isFinite(point[1]),
                );
            console.debug(`[GEOMETRY] LineString: converted ${value.coordinates.length} → ${result.length} points`);
            if (result.length > 0) {
                console.debug(`[GEOMETRY] First point (LineString): [${result[0][0].toFixed(6)}, ${result[0][1].toFixed(6)}]`);
                console.debug(`[GEOMETRY] Last point (LineString): [${result[result.length - 1][0].toFixed(6)}, ${result[result.length - 1][1].toFixed(6)}]`);
            }
            if (value.coordinates.length > 0) {
                console.debug(`[GEOMETRY] Original [lon,lat]: [${value.coordinates[0][0]}, ${value.coordinates[0][1]}]`);
                console.debug(`[GEOMETRY] Converted [lat,lon]: [${result[0][0]}, ${result[0][1]}]`);
            }
            return result;
        }

        if (value.type === "MultiLineString") {
            const result = value.coordinates
                .flatMap((line) =>
                    Array.isArray(line)
                        ? line
                            .filter((point) => Array.isArray(point) && point.length >= 2)
                            .map((point) => [Number(point[1]), Number(point[0])])
                        : [],
                )
                .filter(
                    (point) => Number.isFinite(point[0]) && Number.isFinite(point[1]),
                );
            console.debug(`[GEOMETRY] MultiLineString: converted to ${result.length} points`);
            return result;
        }

        console.warn(`[GEOMETRY] Unsupported geometry type: ${value.type}`);
        return [];
    }

    function haversineMeters(aLat, aLon, bLat, bLon) {
        const earth = 6371000;

        const dLat = ((bLat - aLat) * Math.PI) / 180;

        const dLon = ((bLon - aLon) * Math.PI) / 180;

        const lat1 = (aLat * Math.PI) / 180;

        const lat2 = (bLat * Math.PI) / 180;

        const a =
            Math.sin(dLat / 2) ** 2 +
            Math.cos(lat1) * Math.cos(lat2) * Math.sin(dLon / 2) ** 2;

        return 2 * earth * Math.atan2(Math.sqrt(a), Math.sqrt(1 - a));
    }

    // Off route = farther than OFF_ROUTE_METERS from the route line for
    // OFF_ROUTE_FIXES fixes in a row (one bad fix between buildings must not reroute).
    const OFF_ROUTE_METERS = 50;
    const OFF_ROUTE_FIXES = 3;
    const REROUTE_COOLDOWN_MS = 10000;
    // A fix within this distance of the route line is matched onto it for guidance.
    const ROUTE_MATCH_METERS = 50;

    // Distance from a point to the segment a-b (metres, local equirectangular
    // projection) and the position along it (0..1).
    function projectOntoSegment(latitude, longitude, a, b) {
        const latFactor = 111320;
        const lonFactor = 111320 * Math.cos(((a[0] + b[0] + latitude) / 3) * Math.PI / 180);
        const px = longitude * lonFactor;
        const py = latitude * latFactor;
        const x1 = a[1] * lonFactor;
        const y1 = a[0] * latFactor;
        const dx = b[1] * lonFactor - x1;
        const dy = b[0] * latFactor - y1;
        const lengthSquared = dx * dx + dy * dy;
        const t = lengthSquared > 0
            ? Math.min(1, Math.max(0, ((px - x1) * dx + (py - y1) * dy) / lengthSquared))
            : 0;
        const cx = x1 + t * dx - px;
        const cy = y1 + t * dy - py;

        return { distance: Math.sqrt(cx * cx + cy * cy), fraction: t };
    }

    // Distance to the route LINE (its segments). Measuring to the route points only
    // reported hundreds of metres on long straight segments and rerouted on route.
    function distanceToRouteMeters(latitude, longitude) {
        const coordinates = state.routeCoordinates;

        if (coordinates.length === 0) {
            return null;
        }

        if (coordinates.length === 1) {
            return haversineMeters(latitude, longitude, coordinates[0][0], coordinates[0][1]);
        }

        let best = Infinity;

        for (let i = 0; i < coordinates.length - 1; i++) {
            best = Math.min(
                best,
                projectOntoSegment(latitude, longitude, coordinates[i], coordinates[i + 1]).distance,
            );
        }

        return Number.isFinite(best) ? best : null;
    }

    function distanceToManeuverMeters(position, maneuver) {
        if (!position || !maneuver) {
            return null;
        }

        const latitude = Number(maneuver.latitude);

        const longitude = Number(maneuver.longitude);

        if (!Number.isFinite(latitude) || !Number.isFinite(longitude)) {
            return null;
        }

        return haversineMeters(
            Number(position.latitude),
            Number(position.longitude),
            latitude,
            longitude,
        );
    }

    function getCurrentGpsPosition() {
        const position = window.ProMap.Gps?.getPosition?.();

        if (!position) {
            return null;
        }

        const latitude = Number(position.latitude ?? position.coords?.latitude);

        const longitude = Number(position.longitude ?? position.coords?.longitude);

        if (!Number.isFinite(latitude) || !Number.isFinite(longitude)) {
            return null;
        }

        return {
            latitude,
            longitude,

            accuracy: Number(position.accuracy ?? position.coords?.accuracy),

            heading: Number(position.heading ?? position.coords?.heading),

            speed: Number(position.speed ?? position.coords?.speed),

            timestamp: position.timestamp ?? position.coords?.timestamp,
        };
    }

    // ============================================================
    // LOCAL MAP ASSETS
    // ============================================================

    function loadCssOnce(href, id) {
        return new Promise((resolve, reject) => {
            const existing = document.getElementById(id);

            if (existing) {
                resolve();
                return;
            }

            const link = document.createElement("link");

            link.id = id;
            link.rel = "stylesheet";
            link.href = href;

            link.onload = () => resolve();

            link.onerror = () =>
                reject(new Error(`Lokalni CSS nije moguće učitati: ${href} `));

            document.head.appendChild(link);
        });
    }

    function loadScriptOnce(src, globalName) {
        return new Promise((resolve, reject) => {
            if (globalName && window[globalName]) {
                resolve(window[globalName]);
                return;
            }

            const existing = document.querySelector(`script[src = "${src}"]`);

            if (existing) {
                existing.addEventListener(
                    "load",
                    () => resolve(globalName ? window[globalName] : undefined),
                    { once: true },
                );

                existing.addEventListener(
                    "error",
                    () =>
                        reject(
                            new Error(`Lokalni JavaScript nije moguće učitati: ${src} `),
                        ),
                    { once: true },
                );

                return;
            }

            const script = document.createElement("script");

            script.src = src;
            script.async = false;

            script.onload = () =>
                resolve(globalName ? window[globalName] : undefined);

            script.onerror = () =>
                reject(new Error(`Lokalni JavaScript nije moguće učitati: ${src} `));

            document.head.appendChild(script);
        });
    }

    async function ensureLocalMapLibraries() {
        await loadCssOnce(LOCAL_MAPLIBRE_CSS, LOCAL_MAPLIBRE_CSS_ID);

        const maplibregl = await loadScriptOnce(LOCAL_MAPLIBRE_JS, "maplibregl");

        const pmtiles = await loadScriptOnce(LOCAL_PMTILES_JS, "pmtiles");

        if (!maplibregl) {
            throw new Error("MapLibre GL JS nije dostupan.");
        }

        if (!pmtiles) {
            throw new Error("PMTiles JS nije dostupan.");
        }

        return {
            maplibregl,
            pmtiles,
        };
    }

    async function loadMapLibre() {
        if (window.__promapMapLibreInstance) {
            return window.__promapMapLibreInstance;
        }

        const { maplibregl } = await ensureLocalMapLibraries();

        if (
            !maplibregl ||
            typeof maplibregl.Map !== "function" ||
            typeof maplibregl.addProtocol !== "function"
        ) {
            throw new Error("Lokalni MapLibre paket nije validan.");
        }

        window.__promapMapLibreInstance = maplibregl;

        console.info("[ProMap Navigation] Local MapLibre loaded:", {
            version: maplibregl.version ?? "unknown",

            hasMap: typeof maplibregl.Map === "function",

            hasAddProtocol: typeof maplibregl.addProtocol === "function",
        });

        return maplibregl;
    }

    function loadPmtiles() {
        if (window.pmtiles) {
            return window.pmtiles;
        }

        throw new Error("PMTiles JS nije učitan iz lokalnog paketa.");
    }

    async function ensurePmtilesProtocol() {
        if (window.__promapPmtilesProtocolRegistered) {
            return;
        }

        const maplibregl = await loadMapLibre();

        if (!window.pmtiles || typeof window.pmtiles.Protocol !== "function") {
            throw new Error("Lokalni PMTiles nije učitan.");
        }

        const protocol = new window.pmtiles.Protocol();
        // Labels in Latin script (promap-latin-tiles.js), the raw tiles otherwise.
        maplibregl.addProtocol("pmtiles", window.ProMapLatinTiles ? window.ProMapLatinTiles.handler(protocol) : protocol.tile);
        window.__promapPmtilesProtocol = protocol;
        window.__promapPmtilesProtocolRegistered = true;
        console.info("[ProMap Navigation] PMTiles protocol registered.");
    }

    // ============================================================
    // LOCAL MAP HOST
    // ============================================================

    function prepareLocalMapHost(mapElement) {
        if (state.localMap.host) {
            return state.localMap.host;
        }

        const host = document.createElement("div");
        host.id = "promap-local-osm-map";
        host.setAttribute("aria-hidden", "true");
        Object.assign(host.style, {
            position: "absolute",

            inset: "0",
            width: "100%",
            height: "100%",
            zIndex: "0",
            pointerEvents: "none",
            visibility: "hidden",
            overflow: "hidden",
            borderRadius: "inherit",
            background: "#031712",
        });

        mapElement.appendChild(host);
        state.localMap.host = host;
        return host;
    }

    function syncLocalMapBackground() {
        const localMap = state.localMap.map;
        const leafletMap = state.map;

        if (!localMap || !leafletMap) {
            return;
        }

        const center = leafletMap.getCenter();
        const zoom = leafletMap.getZoom();
        const roundedZoom = Number(zoom.toFixed(2));
        const roundedLat = Number(center.lat.toFixed(6));
        const roundedLng = Number(center.lng.toFixed(6));

        if (
            state.localMap.lastSyncZoom === roundedZoom &&
            state.localMap.lastSyncCenter?.lat === roundedLat &&
            state.localMap.lastSyncCenter?.lng === roundedLng
        ) {
            return;
        }

        try {
            localMap.jumpTo({
                center: [center.lng, center.lat],
                zoom,
                bearing: 0,
                pitch: 0,
            });

            state.localMap.lastSyncZoom = roundedZoom;
            state.localMap.lastSyncCenter = {
                lat: roundedLat,
                lng: roundedLng,
            };
        } catch {
            // Ignore transient lifecycle errors.
        }
    }

    function scheduleLocalMapBackgroundSync() {
        if (state.localMap.syncFrame) {
            return;
        }

        state.localMap.syncFrame = window.requestAnimationFrame(() => {
            state.localMap.syncFrame = 0;
            syncLocalMapBackground();
        });
    }

    function setLocalMapHostVisible(visible) {
        const host = state.localMap.host;

        if (!host) {
            return;
        }

        host.style.visibility = visible ? "visible" : "hidden";

        state.localMap.visible = Boolean(visible);

        if (state.map) {
            state.map.getContainer().style.background = visible
                ? "transparent"
                : "#031712";
        }
    }

    // ============================================================
    // LOCAL MAP STYLE
    // ============================================================

    let localMapStylePromise = null;

    async function loadLocalMapStyle(mapElement) {
        try {
            const maplibregl = await loadMapLibre();
            await ensurePmtilesProtocol();

            localMapStylePromise ??= fetch(chosenMapStyle(), {
                headers: {
                    Accept: "application/json",
                },

                credentials: "same-origin",
                cache: "no-store",
            }).then(async (response) => {
                if (!response.ok) {
                    throw new Error(`promap-dark3.json HTTP ${response.status}`);
                }

                return response.json();
            });

            const rawStyle = await localMapStylePromise;

            const style = JSON.parse(
                JSON.stringify(rawStyle).replaceAll(
                    "__PROMAP_PM_TILES_URL__",
                    PROMAP_PMTILES_ENDPOINT,
                ),
            );

            if (Number(style.version) !== 8) {
                throw new Error("promap-dark3.json mora biti MapLibre Style v8.");
            }

            if (!Array.isArray(style.layers)) {
                throw new Error("promap-dark3.json nema layers array.");
            }

            const map = new maplibregl.Map({
                container:
                    mapElement,
                style,
                center: [50.064671, 0.628492],
                zoom: 8,
                attributionControl: true,
                interactive: false,
                dragPan: false,
                scrollZoom: false,
                boxZoom: false,
                doubleClickZoom: false,
                dragRotate: false,
                keyboard: false,
                touchZoomRotate: false,
            });

            await new Promise((resolve, reject) => {
                let settled = false;

                const timer = window.setTimeout(() => {
                    if (settled) {
                        return;
                    }

                    settled = true;

                    reject(
                        new Error(
                            "Local OSM / PMTiles mapa nije učitana u roku od 30 sekundi.",
                        ),
                    );
                }, 30000);

                map.once("load", () => {
                    if (settled) {
                        return;
                    }

                    if (window.ProMapMapIcons) {
                        window.ProMapMapIcons.init(map);
                    }


                    settled = true;
                    window.clearTimeout(timer);
                    resolve();
                });

                map.once("error", (event) => {
                    console.error("[ProMap Navigation] MapLibre load error:", event?.error || event);
                    if (settled) {
                        return;
                    }

                    settled = true;
                    window.clearTimeout(timer);
                    reject(event?.error || new Error("MapLibre resource error."));
                });
            });

            console.info("[ProMap Navigation] LOCAL PMTILES MAP LOADED");

            return map;
        } catch (error) {
            console.error("[ProMap Navigation] Local OSM map FAILED:", error);

            throw error;
        }
    }

    async function activateLocalBaseMap(mapElement) {
        if (!state.map || !window.ProMap.MapLayers?.attach) {
            return;
        }

        const record = await window.ProMap.MapLayers.attach(state.map, {
            archiveUrl: PROMAP_PMTILES_ENDPOINT,
        });

        if (!record?.maplibreMap) {
            return;
        }

        state.localMap.host = record.host ?? prepareLocalMapHost(mapElement);
        state.localMap.map = record.maplibreMap;
        state.localMap.ready = true;
        state.localMap.failed = false;
        state.localMap.archive = record.archiveUrl ?? PROMAP_PMTILES_ENDPOINT;

        if (!state.localMap.enhancements && window.ProMap.MapEnhancements?.install) {
            state.localMap.enhancements = window.ProMap.MapEnhancements.install(record.maplibreMap, {
                visibleGroups: {
                    route: true,
                    restrictions: true,
                    fleet: false,
                    poi: true,
                    elevation: false,
                },
            });
            console.info("[ProMap Navigation] Map enhancements ready.");

            window.dispatchEvent(
                new CustomEvent("promap:map-enhancements-ready", {
                    detail: {
                        map: state.map,
                        enhancements: state.localMap.enhancements,
                    },
                })
            );
        }

        setLocalMapHostVisible(true);
        scheduleLocalMapBackgroundSync();

        window.setTimeout(() => {
            state.localMap.enhancements?.setGroupVisible?.("fleet", true);
            state.localMap.enhancements?.startFleetPolling?.({
                intervalMs: 30000,
                initialDelayMs: 1200,
            });
        }, 600);

        try {
            state.localMap.map?.resize();
            scheduleLocalMapBackgroundSync();
        } catch {
            // Ignore resize errors.
        }
    }

    function deactivateLocalBaseMap() {
        setLocalMapHostVisible(false);
    }

    // ============================================================
    // MAP
    // ============================================================

    // function initializeMap() {
    //     const mapElement = $("navMap");

    //     if (!mapElement) {
    //         console.error("[ProMap Navigation] #navMap nije pronađen u DOM-u.");

    //         return;
    //     }

    //     if (!window.L) {
    //         console.error("[ProMap Navigation] Leaflet nije učitan lokalno.");

    //         showError("Leaflet nije učitan. Proveri _Layout.cshtml.");

    //         return;
    //     }

    //     if (state.map) {
    //         state.map.invalidateSize();
    //         return;
    //     }

    //     state.map = L.map(mapElement, {
    //         zoomControl: true,
    //         preferCanvas: true,
    //         minZoom: 3,
    //         maxZoom: 22,
    //         zoomSnap: 0.25,
    //         zoomDelta: 0.5,
    //         wheelPxPerZoomLevel: 90,
    //         attributionControl: true,
    //         scrollWheelZoom: true,
    //         dragging: true,
    //         doubleClickZoom: true,
    //         boxZoom: true,
    //         keyboard: true,
    //         touchZoom: true,
    //         tapHold: true,
    //         zoomAnimation: false,
    //         fadeAnimation: false,
    //         markerZoomAnimation: false,
    //     }).setView(
    //         mapElement ? [50.2, 9.75] : [50, 12.5],
    //         mapElement ? 4.35 : 4.15,
    //     );

    //     L.control.scale({
    //         imperial: false,
    //         position: "bottomleft",
    //     }).addTo(state.map);

    //     mapElement.style.position = mapElement.style.position || "relative";
    //     mapElement.style.overflow = "hidden";
    //     mapElement.style.background = "#031712";

    //     prepareLocalMapHost(mapElement);

    //     // --------------------------------------------------------
    //     // MAP MOVEMENT
    //     // --------------------------------------------------------

    //     state.map.on("move", () => {
    //         if (state.localMap.visible) {
    //             scheduleLocalMapBackgroundSync();
    //         }
    //     });

    //     state.map.on("moveend zoomend viewreset resize", () => {
    //         if (state.localMap.visible) {
    //             scheduleLocalMapBackgroundSync();
    //         }
    //     });

    //     state.map.on("dragstart", () => {
    //         if (state.live) {
    //             state.liveFollow = false;
    //         }
    //     });

    //     // --------------------------------------------------------
    //     // MAP CLICK / POINT PICK
    //     // --------------------------------------------------------

    //     state.map.on("click", (event) => {
    //         if (!state.picking) {
    //             return;
    //         }

    //         const point = {
    //             latitude: event.latlng.lat,

    //             longitude: event.latlng.lng,

    //             label: `${event.latlng.lat.toFixed(6)}, ${event.latlng.lng.toFixed(6)}`,
    //         };

    //         if (state.picking === "start") {
    //             if ($("navStart")) {
    //                 $("navStart").value = point.label;
    //             }

    //             setStart(point);
    //         } else {
    //             if ($("navEnd")) {
    //                 $("navEnd").value = point.label;
    //             }

    //             setDestination(point);
    //         }

    //         state.picking = null;

    //         state.map.getContainer().style.cursor = "";

    //         showError("");
    //     });

    //     requestAnimationFrame(() => {
    //         state.map?.invalidateSize();
    //         state.localMap.map?.resize();
    //         scheduleLocalMapBackgroundSync();
    //     });

    //     window.setTimeout(() => {
    //         state.map?.invalidateSize();
    //         state.localMap.map?.resize();
    //         scheduleLocalMapBackgroundSync();
    //     }, 250);

    //     void activateLocalBaseMap(mapElement);
    // }


    // ============================================================
    // START / DESTINATION
    // ============================================================


    async function initializeMap() {
        const mapElement = $("navMap");

        if (!mapElement) {
            console.error(
                "[ProMap Navigation] #navMap nije pronađen u DOM-u.",
            );

            return false;
        }

        if (!window.ProMap?.MapLayers?.attach) {
            console.error(
                "[ProMap Navigation] MapLayers modul nije učitan.",
            );

            showError(
                "MapLibre MapLayers modul nije učitan. Proveri layout i promap-map-layers.js.",
            );

            return false;
        }

        try {
            console.info(
                "[ProMap Navigation] Initializing MapLibre map...",
            );

            const record =
                await window.ProMap.MapLayers.attach(
                    mapElement,
                    {
                        styleUrl:
                            chosenMapStyle(),

                        pmtilesUrl:
                            PROMAP_PMTILES_ENDPOINT,

                        // Serbia until the first GPS fix or route moves the camera.
                        center: { lat: 44.2, lng: 20.9 },

                        zoom: 6.3,

                        // The driving camera tilts to MOBILE_FOLLOW_PITCH.
                        maxPitch: 72,
                    },
                );

            const map =
                record?.maplibreMap ??
                record?.map ??
                null;

            if (
                !map ||
                typeof map.on !== "function" ||
                typeof map.getSource !== "function" ||
                typeof map.addSource !== "function"
            ) {
                throw new Error(
                    "MapLayers.attach nije vratio validnu MapLibre mapu.",
                );
            }

            state.map = map;
            window.__promapNavigationMap = map;

            state.localMap.host =
                mapElement;

            state.localMap.map =
                state.map;

            state.localMap.ready =
                true;

            state.localMap.failed =
                false;

            state.localMap.visible =
                true;

            state.localMap.archive =
                record.archiveUrl ||
                PROMAP_PMTILES_ENDPOINT;

            window.dispatchEvent(
                new CustomEvent("promap:navigation-map-ready", {
                    detail: { container: mapElement, map },
                }),
            );

            console.info(
                "[ProMap Navigation] MapLibre map ready.",
                {
                    archive:
                        state.localMap.archive,

                    maplibreVersion:
                        window.maplibregl?.version ??
                        "unknown",

                    hasMap:
                        Boolean(state.map),

                    hasSources:
                        typeof state.map
                            .getSource ===
                        "function",

                    hasLayers:
                        typeof state.map
                            .getLayer ===
                        "function",
                },
            );


            /*
             * =====================================================
             * LOCAL MAP ICONS
             * =====================================================
             *
             * promap-dark3.json koristi runtime image ID-jeve:
             *
             * promap-shield-motorway
             * promap-shield-trunk
             * promap-shield-primary
             * promap-shield-secondary
             * promap-shield-tertiary
             * promap-fuel
             * promap-charging
             * promap-parking
             * promap-truck-service
             * promap-hospital
             * promap-police
             * promap-airport
             *
             * Oni moraju biti registrovani na ISTOM MapLibre
             * instance-u koji je napravio MapLayers.attach().
             */

            if (window.ProMapMapIcons) {
                window.ProMapMapIcons.init(
                    state.map,
                    {
                        debug: true
                    }
                ).then(result => {
                    console.info(
                        "[ProMap Navigation] Map icons:",
                        result
                    );
                });
            } else {
                console.warn(
                    "[ProMap Navigation] ProMapMapIcons nije učitan."
                );
            }


            /*
             * =====================================================
             * MAP ENHANCEMENTS
             * =====================================================
             */

            if (
                !state.localMap.enhancements &&
                window.ProMap
                    ?.MapEnhancements
                    ?.install
            ) {
                state.localMap.enhancements =
                    window.ProMap.MapEnhancements.install(
                        state.map,
                        {
                            visibleGroups: {
                                route: true,
                                restrictions: true,
                                traffic: false,
                                incidents: false,
                                fleet: false,
                                poi: true,
                                weather: false,
                                elevation: false,
                            },
                        },
                    );

                console.info(
                    "[ProMap Navigation] Map enhancements ready.",
                );

                /*
                 * Panel sada zna da je MapLibre +
                 * MapEnhancementState spreman.
                 */
                window.dispatchEvent(
                    new CustomEvent(
                        "promap:map-enhancements-ready",
                        {
                            detail: {
                                map:
                                    state.map,

                                enhancements:
                                    state.localMap
                                        .enhancements,
                            },
                        },
                    ),
                );

                applyPendingMobilePayload();
            }

            /*
             * =====================================================
             * MAP INTERACTION
             * =====================================================
             */

            state.map.on(
                "dragstart",
                () => {
                    if (state.live) {
                        state.liveFollow =
                            false;
                    }
                },
            );

            state.map.on(
                "click",
                (event) => {
                    if (!state.picking) {
                        return;
                    }

                    const latitude =
                        Number(
                            event?.lngLat?.lat,
                        );

                    const longitude =
                        Number(
                            event?.lngLat?.lng,
                        );

                    if (
                        !Number.isFinite(
                            latitude,
                        ) ||
                        !Number.isFinite(
                            longitude,
                        )
                    ) {
                        return;
                    }

                    const point = {
                        latitude,
                        longitude,

                        label:
                            `${latitude.toFixed(6)}, ` +
                            `${longitude.toFixed(6)}`,
                    };

                    if (
                        state.picking ===
                        "start"
                    ) {
                        if ($("navStart")) {
                            $("navStart").value =
                                point.label;
                        }

                        setStart(point);
                    } else {
                        if ($("navEnd")) {
                            $("navEnd").value =
                                point.label;
                        }

                        setDestination(
                            point,
                        );
                    }

                    state.picking =
                        null;

                    if (
                        typeof state.map
                            .getCanvas ===
                        "function"
                    ) {
                        state.map
                            .getCanvas()
                            .style.cursor =
                            "";
                    }

                    showError("");
                },
            );

            /*
             * IMPORTANT:
             *
             * Nikada ne dodavati:
             *
             * state.map.on("resize", () => {
             *     state.map.resize();
             * });
             *
             * To pravi beskonačnu resize petlju.
             */

            window.setTimeout(
                () => {
                    if (
                        state.map &&
                        typeof state.map
                            .resize ===
                        "function"
                    ) {
                        state.map.resize();
                    }

                    if (
                        state.localMap?.map &&
                        state.localMap.map !==
                        state.map &&
                        typeof state.localMap
                            .map.resize ===
                        "function"
                    ) {
                        state.localMap.map
                            .resize();
                    }

                    if (
                        state.localMap
                            ?.visible
                    ) {
                        scheduleLocalMapBackgroundSync();
                    }
                },
                250,
            );

            return true;
        } catch (error) {
            console.error(
                "[ProMap Navigation] MapLibre initialization failed:",
                error,
            );

            state.map = null;

            state.localMap.ready =
                false;

            state.localMap.failed =
                true;

            state.localMap.visible =
                false;

            state.localMap.lastError =
                error;

            state.localMap.enhancements =
                null;

            showError(
                error?.message ||
                "MapLibre mapa nije mogla da se inicijalizuje.",
            );

            return false;
        }
    }

    function setStart(point) {
        const normalized = normalizePoint(point);

        if (!normalized) {
            return false;
        }

        state.start = normalized;

        setText(
            "navStartResolved",
            normalized.label ||
            `${normalized.latitude.toFixed(6)}, ` +
            `${normalized.longitude.toFixed(6)}`,
        );

        if (state.map) {
            state.startMarker?.remove();

            const label =
                normalized.label ||
                `${normalized.latitude.toFixed(6)}, ` +
                `${normalized.longitude.toFixed(6)}`;

            state.startMarker =
                createMapMarker(
                    normalized.latitude,
                    normalized.longitude,
                    "start",
                    `<strong>START</strong><br>${escapeHtml(label)}`,
                );
        }

        return true;
    }


    function createMapMarker(
        latitude,
        longitude,
        type,
        html,
    ) {
        const maplibregl = window.maplibregl;

        if (
            !maplibregl ||
            typeof maplibregl.Marker !== "function" ||
            !state.map
        ) {
            return null;
        }

        const element =
            document.createElement("div");

        element.className =
            `promap-nav-marker promap-nav-marker-${type}`;

        // In the app the map stays clean: icon-only markers, no label or popup.
        if (state.mobileMode) {
            html = "";
        }

        element.innerHTML = html;

        const marker =
            new maplibregl.Marker({
                element,
                anchor: "center",
            })
                .setLngLat([
                    longitude,
                    latitude,
                ])
                .addTo(state.map);

        if (html) {
            marker
                .setPopup(
                    new maplibregl.Popup({
                        offset: 18,
                    }).setHTML(html),
                );
        }

        return marker;
    }




    function setDestination(point) {
        const normalized = normalizePoint(point);

        if (!normalized) {
            return false;
        }

        state.destination = normalized;

        setText(
            "navEndResolved",
            normalized.label ||
            `${normalized.latitude.toFixed(6)}, ` +
            `${normalized.longitude.toFixed(6)}`,
        );

        if (state.map) {
            state.destinationMarker?.remove();

            const label =
                normalized.label ||
                `${normalized.latitude.toFixed(6)}, ` +
                `${normalized.longitude.toFixed(6)}`;

            state.destinationMarker =
                createMapMarker(
                    normalized.latitude,
                    normalized.longitude,
                    "destination",
                    `<strong>ODREDIŠTE</strong><br>${escapeHtml(label)}`,
                );
        }

        return true;
    }

    // ============================================================
    // GEOCODING
    // ============================================================

    async function geocode(query) {
        // The truck's position, else the map centre: the nearer place of the same name first.
        const near = state.currentPosition ??
            (state.map?.getCenter ? { latitude: state.map.getCenter().lat, longitude: state.map.getCenter().lng } : null);
        const nearQuery = near && Number.isFinite(near.latitude) && Number.isFinite(near.longitude)
            ? `&lat=${near.latitude.toFixed(5)}&lon=${near.longitude.toFixed(5)}`
            : "";
        const response = await fetch(
            `/api/geocode?q=${encodeURIComponent(query)}&limit=8${nearQuery}`,
            {
                headers: {
                    Accept: "application/json",
                },
            },
        );

        let payload = null;

        try {
            payload = await response.json();
        } catch {
            payload = null;
        }

        if (!response.ok) {
            throw new Error(
                payload?.message || `Geocoding API HTTP ${response.status}`,
            );
        }

        return Array.isArray(payload) ? payload : [];
    }

    // Kinds of the place index (server /api/geocode "type").
    const PLACE_KINDS = {
        city: { glyph: "🏙️", label: "Grad" },
        town: { glyph: "🏙️", label: "Mesto" },
        village: { glyph: "🏘️", label: "Selo" },
        suburb: { glyph: "🏘️", label: "Naselje" },
        hamlet: { glyph: "🏘️", label: "Zaselak" },
        street: { glyph: "🛣️", label: "Ulica" },
        fuel: { glyph: "⛽", label: "Pumpa" },
        truckstop: { glyph: "🚛", label: "Stajalište za kamione" },
        truckparking: { glyph: "🅿️", label: "Parking za kamione" },
        bordercrossing: { glyph: "🛂", label: "Granični prelaz" },
        company: { glyph: "🏢", label: "Firma" },
        factory: { glyph: "🏭", label: "Fabrika" },
        warehouse: { glyph: "📦", label: "Magacin" },
    };

    function distanceKm(a, b) {
        const lat = ((a.latitude + b.latitude) / 2) * Math.PI / 180;
        const dx = (b.longitude - a.longitude) * 111.32 * Math.cos(lat);
        const dy = (b.latitude - a.latitude) * 110.54;
        return Math.sqrt(dx * dx + dy * dy);
    }

    function clearSuggestions(target) {
        const box = $(
            target === "start" ? "navStartSuggestions" : "navEndSuggestions",
        );

        if (box) {
            box.innerHTML = "";
        }
    }

    function renderSuggestions(target, items) {
        const box = $(
            target === "start" ? "navStartSuggestions" : "navEndSuggestions",
        );

        if (!box) {
            return;
        }

        box.innerHTML = "";

        if (items.length === 0) {
            const empty = document.createElement("div");
            empty.className = "nav-suggestion-empty";
            empty.textContent = "Nema rezultata. Probajte samo naziv mesta ili ulice.";
            box.appendChild(empty);
            return;
        }

        for (const item of items.slice(0, 8)) {
            const point = normalizePoint(item);

            if (!point) {
                continue;
            }

            const button = document.createElement("button");

            button.type = "button";

            button.className = "nav-suggestion";

            const display =
                point.label ||
                `${point.latitude.toFixed(6)}, ${point.longitude.toFixed(6)}`;

            // Icon and kind (pumpa, parking za kamione, granični prelaz...), distance from the
            // truck or the map centre, then where: the right place is clear at a glance.
            const kind = PLACE_KINDS[String(item.type ?? "").toLowerCase()];
            const [title, ...rest] = display.split(",");
            const near = state.currentPosition;
            const km = near ? distanceKm(near, point) : null;
            const subtitle = [kind?.label, km === null ? null : km < 1 ? `${Math.round(km * 1000)} m` : `${km < 10 ? km.toFixed(1) : Math.round(km)} km`, rest.join(",").trim()]
                .filter(Boolean)
                .join(" · ");

            const icon = document.createElement("span");
            icon.className = "nav-suggestion-icon";
            icon.setAttribute("aria-hidden", "true");
            icon.textContent = kind?.glyph ?? "📌";
            const text = document.createElement("span");
            text.className = "nav-suggestion-text";
            const strong = document.createElement("strong");
            strong.textContent = title.trim();
            const small = document.createElement("small");
            small.textContent = subtitle;
            text.append(strong, small);
            button.append(icon, text);
            button.title = display;

            button.addEventListener("click", () => {
                if (target === "start") {
                    if ($("navStart")) {
                        $("navStart").value = display;
                    }

                    setStart({
                        ...point,
                        label: display,
                    });
                } else {
                    if ($("navEnd")) {
                        $("navEnd").value = display;
                    }

                    setDestination({
                        ...point,
                        label: display,
                    });
                }

                clearSuggestions(target);

                showError("");
            });

            box.appendChild(button);
        }
    }

    function scheduleGeocode(target) {
        const input = $(target === "start" ? "navStart" : "navEnd");

        if (!input) {
            return;
        }

        clearTimeout(state.geocodeTimers[target]);

        const value = input.value.trim();

        if (target === "start") {
            state.start = null;

            setText("navStartResolved", "Nije još potvrđeno");
        } else {
            state.destination = null;

            setText("navEndResolved", "Nije još potvrđeno");
        }

        const coordinate = parseCoordinateText(value);

        if (coordinate) {
            const resolved = {
                ...coordinate,

                label: `${coordinate.latitude.toFixed(6)}, ${coordinate.longitude.toFixed(6)}`,
            };

            target === "start" ? setStart(resolved) : setDestination(resolved);

            clearSuggestions(target);

            return;
        }

        if (value.length < 2) {
            clearSuggestions(target);

            return;
        }

        // Only the newest request may fill the list: a slow answer to "Beo" must not replace
        // the answer to "Beograd".
        const request = (state.geocodeRequests[target] = (state.geocodeRequests[target] ?? 0) + 1);
        state.geocodeTimers[target] = window.setTimeout(async () => {
            try {
                const items = await geocode(value);

                if (request !== state.geocodeRequests[target]) {
                    return;
                }

                renderSuggestions(target, items);
            } catch (error) {
                console.warn("[ProMap Navigation] Geocoding error:", error);
            }
        }, 300);
    }

    async function resolveInput(target) {
        const input = $(target === "start" ? "navStart" : "navEnd");

        if (!input) {
            return false;
        }

        const value = input.value.trim();

        const coordinate = parseCoordinateText(value);

        if (coordinate) {
            const resolved = {
                ...coordinate,

                label: `${coordinate.latitude.toFixed(6)}, ${coordinate.longitude.toFixed(6)}`,
            };

            return target === "start" ? setStart(resolved) : setDestination(resolved);
        }

        if (value.length < 2) {
            return false;
        }

        const items = await geocode(value);

        const point = normalizePoint(items[0]);

        if (!point) {
            return false;
        }

        const display =
            point.label ||
            `${point.latitude.toFixed(6)}, ${point.longitude.toFixed(6)}`;

        input.value = display;

        return target === "start"
            ? setStart({
                ...point,
                label: display,
            })
            : setDestination({
                ...point,
                label: display,
            });
    }

    // ============================================================
    // TRUCK / REQUEST
    // ============================================================

    function truckFromForm() {
        return {
            grossWeightT: numberValue("navWeight", 40),

            heightM: numberValue("navHeight", 4),

            widthM: numberValue("navWidth", 2.55),

            lengthM: numberValue("navLength", 16.5),

            axleLoadT: numberValue("navAxleLoad", 10),

            axles: Math.max(1, Math.round(numberValue("navAxles", 5))),

            isHgv: true,
            commercial: true,

            hazmat: $("navHazmat")?.checked ?? false,

            goods: null,

            adrClass: $("navAdrClass")?.value?.trim() || null,

            vehicleClass: "HeavyGoods",

            maxSpeedKmh: numberValue("navMaxSpeed", 90),
        };
    }

    function validateTruck() {
        if (state.profile !== "truck") {
            return null;
        }

        const checks = [
            ["navWeight", "Masa"],

            ["navHeight", "Visina"],

            ["navWidth", "Širina"],

            ["navLength", "Dužina"],

            ["navAxleLoad", "Osovinsko opterećenje"],

            ["navAxles", "Broj osovina"],

            ["navMaxSpeed", "Maksimalna brzina"],
        ];

        for (const [id, label] of checks) {
            const value = numberValue(id, NaN);

            if (!Number.isFinite(value) || value <= 0) {
                return `${label} mora biti veća od 0.`;
            }
        }

        return null;
    }

    function requestState() {
        return {
            start: state.start,

            destination: state.destination,

            profile: state.profile,

            avoidRestricted: $("navAvoid")?.checked ?? true,

            departureAt: new Date().toISOString(),

            truck: state.profile === "truck" ? truckFromForm() : null,
        };
    }

    // ============================================================
    // ROUTE RESULT
    // ============================================================

    function clearRouteLayers() {
        state.routeLayers = [];

        state.routeCoordinates = [];

        state.routeCumulativeDistances = [];

        if (state.localMap.enhancements) {
            state.localMap.enhancements.setRoute(
                {
                    routes: [],
                },
                0,
            );
        }
    }
    function clearRouteResult() {
        clearRouteLayers();

        state.routeResponse = null;

        state.selectedRouteIndex = 0;

        state.maneuvers = [];

        state.maneuverIndex = 0;

        state.routeProgressMeters = 0;

        setText("summaryDistance", "—");

        setText("summaryDuration", "—");

        setText("summaryEta", "—");

        setText("summarySafety", "READY");

        setText("summaryDiagnostics", "—");

        setText("mapDistance", "—");

        setText("mapDuration", "—");

        setText("mapEta", "—");

        setText(
            "routeSafeBadge",

            state.profile === "truck" ? "TRUCK SAFE" : "CAR ROUTE",
        );

        setText("nextInstructionIcon", "↑");

        setText("nextInstructionText", "—");

        setText("nextInstructionDistance", "—");

        setText("alternativeCount", "0");

        setText("warningCount", "0");

        setText("maneuverCount", "0");

        if ($("routeAlternatives")) {
            $("routeAlternatives").innerHTML = "";
        }

        if ($("routeWarnings")) {
            $("routeWarnings").innerHTML = "";
        }

        if ($("maneuverList")) {
            $("maneuverList").innerHTML = "";
        }

        if ($("diagnosticHighlights")) {
            $("diagnosticHighlights").innerHTML = "";
        }

        setHidden("mapRouteCard", true);

        setHidden("nextInstruction", true);

        setHidden("alternativesCard", true);

        setHidden("warningsCard", true);

        setHidden("maneuversCard", true);

        setText("diagnosticEngine", "—");

        setText("diagnosticGraph", "—");

        setText("diagnosticStates", "—");

        setText("diagnosticFallback", "—");

        setText("diagnosticStartSnap", "—");

        setText("diagnosticEndSnap", "—");

        setText("diagnosticTraversalCount", "—");

        setText("diagnosticFailureReason", "—");

        setText("diagnosticHighlightTitle", "Edge / road highlights");

        showError("");
    }

    function selectedRoute() {
        const routes = state.routeResponse?.routes;

        if (!Array.isArray(routes) || routes.length === 0) {
            return null;
        }

        return routes[state.selectedRouteIndex] || routes[0];
    }

    function routeViolations(route) {
        if (Array.isArray(route?.analysis?.violations)) {
            return route.analysis.violations;
        }

        if (Array.isArray(state.routeResponse?.violations)) {
            return state.routeResponse.violations;
        }

        return [];
    }

    function updateRouteLayerStyles() {
        if (
            !state.localMap?.map ||
            !state.localMap.enhancements
        ) {
            return;
        }

        const map =
            state.localMap.map;

        if (map.getLayer("route-main")) {
            map.setPaintProperty(
                "route-main",
                "line-opacity",
                1,
            );
        }

        if (map.getLayer("route-alternative")) {
            map.setPaintProperty(
                "route-alternative",
                "line-opacity",
                0.62,
            );
        }

        if (
            map.getLayer(
                "route-main-casing",
            )
        ) {
            map.setPaintProperty(
                "route-main-casing",
                "line-opacity",
                0.95,
            );
        }
    }

    function renderWarnings(violations) {
        const box = $("routeWarnings");

        if (!box) {
            return;
        }

        const items = Array.isArray(violations) ? violations : [];

        box.innerHTML = "";

        for (const item of items) {
            const row = document.createElement("div");

            row.className = "nav-list-item nav-warning-item";

            row.innerHTML = `
                <span class="nav-warning-icon" aria-hidden="true"></span>
                <span>${escapeHtml(item.type || "Ograničenje")}</span>

                <strong>${escapeHtml(
                item.name || item.id || "Ograničenje",
            )}</strong>

                <small>${escapeHtml(
                item.reason || "Aktivno ograničenje na izabranoj ruti.",
            )}</small>
            `;

            box.appendChild(row);
        }

        setText("warningCount", String(items.length));

        setHidden("warningsCard", items.length === 0);
    }

    // ============================================================
    // MANEUVERS
    // ============================================================

    function maneuverIcon(type, modifier) {
        const t = String(type || "").toLowerCase();

        const m = String(modifier || "").toLowerCase();

        if (t === "arrive") {
            return "●";
        }

        if (t === "depart") {
            return "↑";
        }

        if (t === "roundabout" || t === "rotary") {
            return "⟳";
        }

        if (m.includes("uturn")) {
            return "↶";
        }

        if (m.includes("sharp left")) {
            return "↙";
        }

        if (m === "left") {
            return "↰";
        }

        if (m.includes("slight left")) {
            return "↖";
        }

        if (m.includes("sharp right")) {
            return "↘";
        }

        if (m === "right") {
            return "↱";
        }

        if (m.includes("slight right")) {
            return "↗";
        }

        return "↑";
    }

    function buildManeuverInstruction(type, modifier, roadName, roundaboutExit) {
        const t = String(type || "continue").toLowerCase();

        const m = String(modifier || "").toLowerCase();

        const road = roadName ? ` na ${roadName}` : "";

        if (t === "arrive") {
            return "Stigli ste na odredište";
        }

        if (t === "depart") {
            return roadName ? `Krenite na ${roadName}` : "Krenite pravo";
        }

        if (t === "roundabout" || t === "rotary") {
            return roundaboutExit
                ? `Uđite u kružni tok i izađite na ${roundaboutExit}. izlazu${road}`
                : `Uđite u kružni tok${road}`;
        }

        if (m.includes("uturn")) {
            return `Polukružno okretanje${road}`;
        }

        if (m.includes("sharp left")) {
            return `Oštro levo${road}`;
        }

        if (m === "left") {
            return `Skrenite levo${road}`;
        }

        if (m.includes("slight left")) {
            return `Blago levo${road}`;
        }

        if (m.includes("sharp right")) {
            return `Oštro desno${road}`;
        }

        if (m === "right") {
            return `Skrenite desno${road}`;
        }

        if (m.includes("slight right")) {
            return `Blago desno${road}`;
        }

        return roadName ? `Nastavite pravo na ${roadName}` : "Nastavite pravo";
    }

    function normalizeManeuver(item) {
        if (!item) {
            return null;
        }

        const type = item.type || item.maneuver?.type || "continue";

        // ProMap routers send the direction in the type ("slight-right", "uturn");
        // OSRM sends it as a modifier.
        const directionFromType = {
            "left": "left", "right": "right",
            "slight-left": "slight left", "slight-right": "slight right",
            "sharp-left": "sharp left", "sharp-right": "sharp right",
            "uturn": "uturn", "u-turn": "uturn",
        }[String(type).toLowerCase()] ?? null;
        const modifier = item.modifier || item.maneuver?.modifier || directionFromType;

        const roadName = item.roadName || item.name || null;

        const roundaboutExit = item.roundaboutExit ?? item.maneuver?.exit ?? null;

        const distanceMeters = Number(
            item.distanceMeters ??
            item.distanceFromPreviousMeters ??
            item.distance ??
            0,
        );

        const distanceFromRouteStartMeters = Number(
            item.distanceFromRouteStartMeters ?? item.routeDistanceMeters ?? 0,
        );

        const latitude = Number(item.latitude ?? item.maneuver?.latitude);

        const longitude = Number(item.longitude ?? item.maneuver?.longitude);

        const prepared = {
            ...item,

            type,
            modifier,
            roadName,
            roundaboutExit,

            distanceMeters: Number.isFinite(distanceMeters) ? distanceMeters : 0,

            distanceFromRouteStartMeters: Number.isFinite(
                distanceFromRouteStartMeters,
            )
                ? distanceFromRouteStartMeters
                : 0,

            latitude: Number.isFinite(latitude) ? latitude : null,

            longitude: Number.isFinite(longitude) ? longitude : null,

            icon: item.icon || maneuverIcon(type, modifier),

            instruction:
                item.instruction ||
                buildManeuverInstruction(type, modifier, roadName, roundaboutExit),
        };

        if (
            window.ProMap.Maneuvers &&
            typeof window.ProMap.Maneuvers.normalize === "function"
        ) {
            const normalized = window.ProMap.Maneuvers.normalize(prepared);

            return {
                ...prepared,
                ...normalized,

                icon: normalized?.icon || prepared.icon,

                instruction: normalized?.instruction || prepared.instruction,
            };
        }

        return prepared;
    }

    function extractLegManeuvers(legs) {
        const result = [];

        if (!Array.isArray(legs)) {
            return result;
        }

        let cumulativeDistance = 0;

        for (const leg of legs) {
            const steps = Array.isArray(leg?.steps) ? leg.steps : [];

            for (const step of steps) {
                const maneuver = step?.maneuver || {};

                const location = Array.isArray(maneuver.location)
                    ? maneuver.location
                    : Array.isArray(step?.location)
                        ? step.location
                        : null;

                const distance = Number(step?.distance);

                const distanceMeters = Number.isFinite(distance) ? distance : 0;

                const latitude =
                    location && Number.isFinite(Number(location[1]))
                        ? Number(location[1])
                        : null;

                const longitude =
                    location && Number.isFinite(Number(location[0]))
                        ? Number(location[0])
                        : null;

                result.push(
                    normalizeManeuver({
                        type: maneuver.type || "continue",

                        modifier: maneuver.modifier || null,

                        instruction: step.instruction || null,

                        distanceMeters,

                        distanceFromRouteStartMeters: cumulativeDistance,

                        latitude,
                        longitude,

                        roadName: step.name || null,

                        roadRef: step.ref || null,

                        roundaboutExit: maneuver.exit ?? null,
                    }),
                );

                cumulativeDistance += distanceMeters;
            }
        }

        return result.filter(Boolean);
    }

    function buildRouteCumulativeDistances() {
        const coordinates = state.routeCoordinates;

        state.routeCumulativeDistances = [];

        if (!coordinates.length) {
            return;
        }

        state.routeCumulativeDistances = new Array(coordinates.length).fill(0);

        for (let i = 1; i < coordinates.length; i++) {
            state.routeCumulativeDistances[i] =
                state.routeCumulativeDistances[i - 1] +
                haversineMeters(
                    coordinates[i - 1][0],
                    coordinates[i - 1][1],
                    coordinates[i][0],
                    coordinates[i][1],
                );
        }
    }

    // The first stretch of segments (from fromSegment) within ROUTE_MATCH_METERS of
    // the fix, and in it the closest segment; null when none is that close.
    function matchRouteSegment(latitude, longitude, fromSegment) {
        const coordinates = state.routeCoordinates;
        let best = -1;
        let bestDistance = Infinity;
        let bestFraction = 0;
        let lastInside = -1;

        for (let i = fromSegment; i < coordinates.length - 1; i++) {
            const { distance, fraction } = projectOntoSegment(
                latitude, longitude, coordinates[i], coordinates[i + 1]);

            if (distance <= ROUTE_MATCH_METERS) {
                lastInside = i;

                if (distance < bestDistance) {
                    best = i;
                    bestDistance = distance;
                    bestFraction = fraction;
                }
            } else if (best >= 0 && i > lastInside + 3) {
                break; // left the first matching stretch of the route
            }
        }

        return best >= 0 ? { segment: best, fraction: bestFraction } : null;
    }

    // Distance travelled along the route: the fix projected onto its segment (not
    // snapped to the nearest route point), searched forward from the last match so
    // a route that passes the same place twice is matched on the pass ahead.
    function routeProgressFromPosition(position) {
        if (!position || state.routeCoordinates.length < 2) {
            return null;
        }

        const latitude = Number(position.latitude);

        const longitude = Number(position.longitude);

        if (!Number.isFinite(latitude) || !Number.isFinite(longitude)) {
            return null;
        }

        if (state.routeCumulativeDistances.length !== state.routeCoordinates.length) {
            buildRouteCumulativeDistances();
            state.routeProgressSegment = 0;
        }

        const from = Math.max(0, (state.routeProgressSegment || 0) - 2);
        const match =
            matchRouteSegment(latitude, longitude, from) ??
            matchRouteSegment(latitude, longitude, 0);

        if (!match) {
            return null; // off the route: keep the last progress
        }

        const cumulative = state.routeCumulativeDistances;
        const start = cumulative[match.segment] ?? 0;
        const length = (cumulative[match.segment + 1] ?? start) - start;
        const progress = start + match.fraction * length;

        if (match.segment < (state.routeProgressSegment || 0) - 2 ||
            progress < Number(state.routeProgressMeters || 0) - 50) {
            // Matched further back (route restarted / simulation): let the maneuver
            // pointer move back too, it only ever advanced before.
            state.maneuverIndex = 0;
        }

        state.routeProgressSegment = match.segment;
        state.routeProgressMeters = progress;

        return progress;
    }

    function getNextManeuver(position = getCurrentGpsPosition()) {
        if (!state.maneuvers.length) {
            return null;
        }

        if (!position) {
            return (
                state.maneuvers.find((item) => item.type !== "depart") ||
                state.maneuvers[0]
            );
        }

        const progress = routeProgressFromPosition(position);

        if (progress == null) {
            return state.maneuvers[state.maneuverIndex] || state.maneuvers[0];
        }

        const passedTolerance = 18;

        while (
            state.maneuverIndex < state.maneuvers.length - 1 &&
            Number(
                state.maneuvers[state.maneuverIndex].distanceFromRouteStartMeters || 0,
            ) <
            progress - passedTolerance
        ) {
            state.maneuverIndex++;
        }

        while (
            state.maneuverIndex < state.maneuvers.length - 1 &&
            state.maneuvers[state.maneuverIndex].type === "depart"
        ) {
            state.maneuverIndex++;
        }

        return (
            state.maneuvers[state.maneuverIndex] ||
            state.maneuvers[state.maneuvers.length - 1]
        );
    }

    function updateNextInstruction(position = getCurrentGpsPosition()) {
        const maneuver = getNextManeuver(position);

        if (!maneuver) {
            setHidden("nextInstruction", true);

            return;
        }

        let distance =
            Number(maneuver.distanceFromRouteStartMeters) -
            Number(state.routeProgressMeters || 0);

        if (!Number.isFinite(distance) || distance < 0) {
            distance = distanceToManeuverMeters(position, maneuver);
        }

        if (!Number.isFinite(distance) || distance < 0) {
            distance = Number(maneuver.distanceMeters) || 0;
        }

        setText("nextInstructionIcon", maneuver.icon || "↑");

        setText("nextInstructionText", maneuver.instruction || "Nastavite pravo");

        setText("nextInstructionDistance", formatDistance(distance));

        setHidden("nextInstruction", false);
    }

    function renderManeuvers(route) {
        const box = $("maneuverList");

        if (!box) {
            return;
        }

        let source = Array.isArray(state.routeResponse?.maneuvers)
            ? state.routeResponse.maneuvers
            : [];

        let legs = route?.legs;

        if (typeof legs === "string") {
            try {
                legs = JSON.parse(legs);
            } catch {
                legs = null;
            }
        }

        if (!source.length) {
            source = extractLegManeuvers(legs);
        }

        const normalized = source
            .map(normalizeManeuver)
            .filter(Boolean)
            .sort(
                (a, b) =>
                    Number(a.distanceFromRouteStartMeters || 0) -
                    Number(b.distanceFromRouteStartMeters || 0),
            );

        state.maneuvers = normalized;

        state.maneuverIndex = normalized.findIndex(
            (item) => item.type !== "depart",
        );

        if (state.maneuverIndex < 0) {
            state.maneuverIndex = 0;
        }

        state.routeProgressMeters = 0;
        state.routeProgressSegment = 0;
        state.offRouteFixes = 0;

        box.innerHTML = "";

        for (const item of normalized.slice(0, 100)) {
            const row = document.createElement("div");

            row.className = "nav-list-item";

            row.innerHTML = `
                <span>${escapeHtml(item.icon || "↑")}</span>

                <strong>${escapeHtml(
                item.instruction || "Nastavi pravo",
            )}</strong>

                <small>${escapeHtml(
                formatDistance(item.distanceMeters),
            )}</small>
            `;

            box.appendChild(row);
        }

        setText("maneuverCount", String(normalized.length));

        setHidden("maneuversCard", normalized.length === 0);

        updateNextInstruction();
    }

    // ============================================================
    // ALTERNATIVES / DIAGNOSTICS / SUMMARY
    // ============================================================

    function renderAlternatives(routes) {
        const box = $("routeAlternatives");

        if (!box) {
            return;
        }

        box.innerHTML = "";

        if (!Array.isArray(routes) || routes.length <= 1) {
            setText("alternativeCount", "0");

            setHidden("alternativesCard", true);

            return;
        }

        routes.forEach((route, index) => {
            const button = document.createElement("button");

            button.type = "button";

            button.className = "nav-list-item";

            const restricted = Boolean(route?.analysis?.restricted);

            const selected = index === state.selectedRouteIndex;

            button.innerHTML = `
                    <span>Ruta ${index + 1}${selected ? " · izabrana" : ""}</span>
                    <strong>${escapeHtml(
                formatDistance(route.distance),
            )}</strong>
                    <small>${escapeHtml(
                formatDuration(route.duration),
            )}${restricted ? " · restrikcija" : ""}</small>
                `;

            button.addEventListener("click", () => selectRoute(index, true));

            box.appendChild(button);
        });

        setText("alternativeCount", String(routes.length));

        setHidden("alternativesCard", false);
    }

    function renderDiagnosticHighlights(items) {
        const box = $("diagnosticHighlights");

        if (!box) {
            return;
        }

        const highlights = Array.isArray(items)
            ? items.filter((item) => String(item || "").trim().length > 0)
            : [];

        box.innerHTML = "";

        if (!highlights.length) {
            const empty = document.createElement("div");
            empty.className = "nav-list-item muted";
            empty.textContent = "Nema dodatnih dijagnostičkih detalja za izabranu rutu.";
            box.appendChild(empty);
            return;
        }

        highlights.forEach((item, index) => {
            const row = document.createElement("div");
            row.className = "nav-list-item";
            row.innerHTML = `
                <span>Segment ${index + 1}</span>
                <strong>${escapeHtml(item)}</strong>
            `;
            box.appendChild(row);
        });
    }

    function updateDiagnostics(route = selectedRoute()) {
        const diagnostics = state.routeResponse?.diagnostics || state.lastRoutingErrorDiagnostics || {};
        const routeDebug = route?.analysis?.debug || {};
        const highlights = Array.isArray(routeDebug.highlights) && routeDebug.highlights.length
            ? routeDebug.highlights
            : diagnostics.highlights;

        setText("diagnosticEngine", diagnostics.engine || "—");

        setText(
            "diagnosticGraph",

            diagnostics.graphVersion != null ? String(diagnostics.graphVersion) : "—",
        );

        setText(
            "diagnosticStates",

            diagnostics.expandedStates != null
                ? String(diagnostics.expandedStates)
                : "—",
        );

        setText("diagnosticFallback", diagnostics.usedFallback ? "DA" : "NE");

        setText("diagnosticStartSnap", routeDebug.startSnap || diagnostics.startSnap || "—");

        setText("diagnosticEndSnap", routeDebug.endSnap || diagnostics.endSnap || "—");

        setText(
            "diagnosticTraversalCount",
            Number.isFinite(Number(routeDebug.traversalCount))
                ? String(routeDebug.traversalCount)
                : Number.isFinite(Number(diagnostics.traversalCount))
                    ? String(diagnostics.traversalCount)
                    : "—",
        );

        setText("diagnosticFailureReason", diagnostics.failureReason || "—");

        setText(
            "diagnosticHighlightTitle",
            routeDebug.summary || "Edge / road highlights",
        );

        renderDiagnosticHighlights(highlights);

        setEngine(
            diagnostics.engine || "PostGIS",

            Boolean(diagnostics.usedFallback),
        );
    }

    function updateSelectedRouteUi(route) {
        if (!route) {
            return;
        }

        const response = state.routeResponse || {};

        const summary = response.summary || {};

        const violations = routeViolations(route);

        const restricted =
            Boolean(route?.analysis?.restricted) || violations.length > 0;

        const safe = state.profile !== "truck" || !restricted;

        const distance = Number(route.distance ?? summary.distanceMeters);

        const duration = Number(route.duration ?? summary.durationSeconds);

        const eta =
            summary.estimatedArrival ||
            new Date(Date.now() + Math.max(0, duration || 0) * 1000).toISOString();

        setText("summaryDistance", formatDistance(distance));

        setText("summaryDuration", formatDuration(duration));

        setText("summaryEta", formatEta(eta, duration));

        setText("summarySafety", safe ? "SAFE" : "RESTRIKCIJA");

        setText("mapDistance", formatDistance(distance));

        setText("mapDuration", formatDuration(duration));

        setText("mapEta", formatEta(eta, duration));

        const diagnosticParts = [];

        const diagnostics = response.diagnostics || {};
        const routeDebug = route?.analysis?.debug || {};

        if (Number.isFinite(Number(diagnostics.expandedStates))) {
            diagnosticParts.push(`${diagnostics.expandedStates} states`);
        }

        if (diagnostics.graphVersion != null) {
            diagnosticParts.push(`graph ${diagnostics.graphVersion}`);
        }

        if (Number.isFinite(Number(routeDebug.traversalCount))) {
            diagnosticParts.push(`${routeDebug.traversalCount} traversals`);
        }

        if (violations.length) {
            diagnosticParts.push(`${violations.length} warnings`);
        }

        if (diagnostics.usedFallback) {
            diagnosticParts.push("fallback");
        }

        setText(
            "summaryDiagnostics",

            diagnosticParts.length ? diagnosticParts.join(" · ") : "—",
        );

        setText(
            "routeSafeBadge",

            state.profile === "truck"
                ? safe
                    ? "TRUCK SAFE"
                    : "TRUCK WARNING"
                : "CAR ROUTE",
        );

        const routeStatus = $("mapRouteStatus");

        if (routeStatus) {
            routeStatus.textContent = safe ? "Bezbedna" : "Upozorenje";

            routeStatus.classList.toggle("pm-badge-success", safe);

            routeStatus.classList.toggle("pm-badge-danger", !safe);
        }

        // Truck bans the route runs into (server: RouteBanCheck), listed with the restrictions.
        const bans = Array.isArray(state.routeResponse?.bans) ? state.routeResponse.bans : [];
        renderWarnings(violations.concat(bans.map(ban => ({
            type: "Zabrana vožnje",
            name: ban.countryName || ban.countryCode,
            reason: ban.text,
        }))));

        updateDiagnostics(route);

        updateNextInstruction();
    }

    function selectRoute(index, fit = false) {
        const routes = state.routeResponse?.routes;

        if (!Array.isArray(routes) || !routes[index]) {
            return;
        }

        state.selectedRouteIndex = index;

        const route = routes[index];

        state.routeCoordinates = geometryToLatLngs(route.geometry);

        buildRouteCumulativeDistances();

        updateRouteLayerStyles();

        updateSelectedRouteUi(route);

        renderAlternatives(routes);

        renderManeuvers(route);

        if (fit) {
            fitRoute();
        }
    }
    function renderRouteResponse(response) {
        console.debug(
            "[ProMap Navigation] Routing response:",
            response,
        );

        if (
            !response ||
            !Array.isArray(response.routes) ||
            response.routes.length === 0
        ) {
            throw new Error(
                "Routing servis nije vratio nijednu rutu.",
            );
        }

        if (
            !state.localMap.enhancements?.setRoute
        ) {
            throw new Error(
                "MapLibre route layer manager nije spreman.",
            );
        }

        state.routeResponse = response;

        const requestedIndex =
            Number(
                response.selectedRouteIndex ?? 0,
            );

        state.selectedRouteIndex =
            Number.isInteger(requestedIndex) &&
                requestedIndex >= 0 &&
                requestedIndex < response.routes.length
                ? requestedIndex
                : 0;

        const selected =
            response.routes[
            state.selectedRouteIndex
            ] || response.routes[0];

        state.routeCoordinates =
            geometryToLatLngs(
                selected?.geometry,
            );

        state.routeCumulativeDistances = [];

        state.localMap.enhancements.setRoute(
            response,
            state.selectedRouteIndex,
        );

        state.localMap.enhancements.setRestrictions(
            selected?.analysis?.violations ??
            response?.violations ??
            [],
        );

        // Truck bans the route runs into on the way (country, local time). The app shows
        // the warning itself (window.ProMapTruckBans.routeWarning), the web on the map.
        window.ProMapTruckBans?.setRoute?.(
            state.routeCoordinates.map(([lat, lon]) => [lon, lat]),
            Number(selected?.duration ?? response?.summary?.durationSeconds) || 0,
            { showBanner: !state.mobileMode },
        );

        setHidden(
            "mapRouteCard",
            false,
        );

        setHidden(
            "startLiveNavigation",
            false,
        );

        if ($("startLiveNavigation")) {
            $("startLiveNavigation").disabled =
                false;
        }

        updateDiagnostics();

        updateRouteLayerStyles();

        selectRoute(
            state.selectedRouteIndex,
            true,
        );
    }
    // ============================================================
    // ROUTING
    // ============================================================

    async function calculateRoute({ silent = false } = {}) {
        if (state.routing) {
            return false;
        }

        showError("");

        if (!state.start) {
            try {
                await resolveInput("start");
            } catch (error) {
                console.warn("[ProMap Navigation] Start resolve failed:", error);
            }
        }

        if (!state.destination) {
            try {
                await resolveInput("end");
            } catch (error) {
                console.warn("[ProMap Navigation] Destination resolve failed:", error);
            }
        }

        if (!state.start || !state.destination) {
            showError(
                "Izaberi validan start i odredište iz predloga, unesi koordinate ili izaberi tačke na mapi.",
            );

            return false;
        }

        const truckError = validateTruck();

        if (truckError) {
            showError(truckError);

            return false;
        }

        const directDistance = haversineMeters(
            state.start.latitude,
            state.start.longitude,
            state.destination.latitude,
            state.destination.longitude,
        );

        if (directDistance < 10) {
            showError("Start i odredište su preblizu.");

            return false;
        }

        if (
            !window.ProMap.Routing ||
            typeof window.ProMap.Routing.calculate !== "function"
        ) {
            showError("Routing JS modul nije učitan.");

            return false;
        }

        setRoutingUi(true);

        try {
            state.lastRoutingErrorDiagnostics = null;
            const response = await window.ProMap.Routing.calculate(requestState());

            console.debug(`[ROUTING-RESPONSE] Received response with ${response.routes?.length || 0} routes`);

            if (response.routes && response.routes.length > 0) {
                response.routes.forEach((route, idx) => {
                    const geom = route.geometry;
                    console.debug(`[ROUTING-RESPONSE] Route ${idx}: 
                        - type: ${geom?.type}
                        - coordinateCount: ${geom?.coordinates?.length || 0}
                        - distance: ${route.distance}m
                        - duration: ${route.duration}s`);

                    if (geom?.coordinates && geom.coordinates.length > 0) {
                        console.debug(`[ROUTING-RESPONSE] Route ${idx} first [lon,lat]: [${geom.coordinates[0][0]}, ${geom.coordinates[0][1]}]`);
                        console.debug(`[ROUTING-RESPONSE] Route ${idx} last [lon,lat]: [${geom.coordinates[geom.coordinates.length - 1][0]}, ${geom.coordinates[geom.coordinates.length - 1][1]}]`);
                    }
                });
            }

            renderRouteResponse(response);

            // ========================================================
            // PROMAP MAP ENHANCEMENTS
            // Povezuje PostGIS/OSRM rezultat sa aktivnim MapLibre slojevima
            // ========================================================

            state.localMap.enhancements?.setRoute?.(
                response,
                state.selectedRouteIndex,
            );

            const selectedRoute =
                response.routes?.[state.selectedRouteIndex] ??
                response.routes?.[0] ??
                null;

            state.localMap.enhancements?.setRestrictions?.(
                selectedRoute?.analysis?.violations ?? response?.violations ?? [],
            );

            setText("navStatus", "READY");

            if (!silent) {
                showError("");
            }

            return true;
        } catch (error) {
            console.error("[ProMap Navigation] Route calculation failed:", error, error?.payload || error?.responseText || null);
            state.lastRoutingErrorDiagnostics = error?.payload?.postGisDiagnostics || null;
            updateDiagnostics();
            setEngine(
                error?.payload?.postGisDiagnostics?.engine || error?.payload?.postGisCode || "POSTGIS",
                true,
            );
            showError(error?.message || buildRoutingErrorMessage(error));
            return false;
        } finally {
            setRoutingUi(false);
        }
    }
    // ============================================================
    // VEHICLE / POINTS
    // ============================================================

    function applyPreset(value) {
        const preset = PRESETS[value];

        if (!preset) {
            return;
        }

        const values = {
            navWeight: preset.weight,

            navHeight: preset.height,

            navWidth: preset.width,

            navLength: preset.length,

            navAxleLoad: preset.axleLoad,

            navAxles: preset.axles,

            navMaxSpeed: preset.maxSpeed,
        };

        for (const [id, nextValue] of Object.entries(values)) {
            const element = $(id);

            if (element) {
                element.value = String(nextValue);
            }
        }
    }

    function updateVehicleMode() {
        const button = $("calcRoute");

        const strong = button?.querySelector("strong");

        if (strong) {
            strong.textContent =
                state.profile === "truck"
                    ? "Izračunaj truck rutu"
                    : "Izračunaj auto rutu";
        }
    }

    function setProfile(profile) {
        state.profile = profile === "car" ? "car" : "truck";

        $("truckMode")?.classList.toggle("active", state.profile === "truck");

        $("carMode")?.classList.toggle("active", state.profile === "car");

        setText(
            "truckModeBadge",

            state.profile === "truck" ? "HGV" : "CAR",
        );

        setHidden(
            "truckFields",

            state.profile !== "truck",
        );

        setText(
            "routeSafeBadge",

            state.profile === "truck" ? "TRUCK SAFE" : "CAR ROUTE",
        );

        clearRouteResult();

        updateVehicleMode();
    }

    function swapPoints() {
        const oldStart = state.start;

        const oldDestination = state.destination;

        if (oldDestination) {
            setStart(oldDestination);

            if ($("navStart")) {
                $("navStart").value =
                    oldDestination.label ||
                    `${oldDestination.latitude.toFixed(6)}, ${oldDestination.longitude.toFixed(6)}`;
            }
        }

        if (oldStart) {
            setDestination(oldStart);

            if ($("navEnd")) {
                $("navEnd").value =
                    oldStart.label ||
                    `${oldStart.latitude.toFixed(6)}, ${oldStart.longitude.toFixed(6)}`;
            }
        }

        clearRouteResult();
    }

    function activateMapPick(target) {
        if (!state.map) {
            return;
        }

        state.picking = target === "end" ? "destination" : target;

        state.map.getContainer().style.cursor = "crosshair";

        showError(
            state.picking === "start"
                ? "Klikni na mapu da izabereš polaznu tačku."
                : "Klikni na mapu da izabereš odredište.",
        );
    }


    const mobile = window.matchMedia("(max-width: 900px)").matches;
    const wideScreen = window.matchMedia("(min-width: 1500px)").matches;
    const sidePanelWidth = mobile ? 0 : wideScreen ? 600 : 430;
    const topOverlayHeight = mobile ? 150 : 120;
    const bottomOverlayHeight = mobile ? 120 : 150;
    const leftVisualOffset = mobile ? 24 : wideScreen ? 116 : 44;

    function fitRoute() {
        const map = state.map;

        // In the app the driving camera owns the view while it follows the truck;
        // without a GPS fix there is no truck to follow, so show the whole route.
        if (state.mobileMode && state.liveFollow && state.currentPosition) {
            return;
        }

        if (
            !map ||
            typeof map.fitBounds !== "function"
        ) {
            console.warn(
                "[ProMap Navigation] fitRoute: MapLibre mapa nije spremna."
            );
            return false;
        }

        const route = state.routeResponse?.routes?.[
            state.selectedRouteIndex ?? 0
        ] ?? state.routeResponse?.routes?.[0];

        if (!route) {
            console.warn(
                "[ProMap Navigation] fitRoute: ruta ne postoji."
            );
            return false;
        }

        const geometry = route.geometry;

        if (
            !geometry ||
            geometry.type !== "LineString" ||
            !Array.isArray(geometry.coordinates)
        ) {
            console.warn(
                "[ProMap Navigation] fitRoute: nevalidna LineString geometrija.",
                geometry
            );
            return false;
        }

        const coordinates = geometry.coordinates;

        if (coordinates.length === 0) {
            console.warn(
                "[ProMap Navigation] fitRoute: ruta nema koordinata."
            );
            return false;
        }

        /*
         * GeoJSON standard:
         *
         * [longitude, latitude]
         *
         * MapLibre takođe očekuje:
         *
         * [longitude, latitude]
         */

        let minLng = Infinity;
        let minLat = Infinity;
        let maxLng = -Infinity;
        let maxLat = -Infinity;

        let validCount = 0;

        for (const coordinate of coordinates) {
            if (
                !Array.isArray(coordinate) ||
                coordinate.length < 2
            ) {
                continue;
            }

            const lng = Number(coordinate[0]);
            const lat = Number(coordinate[1]);

            if (
                !Number.isFinite(lng) ||
                !Number.isFinite(lat)
            ) {
                continue;
            }

            /*
             * Geografska validacija.
             */
            if (
                lng < -180 ||
                lng > 180 ||
                lat < -90 ||
                lat > 90
            ) {
                continue;
            }

            minLng = Math.min(minLng, lng);
            minLat = Math.min(minLat, lat);
            maxLng = Math.max(maxLng, lng);
            maxLat = Math.max(maxLat, lat);

            validCount++;
        }

        if (
            validCount === 0 ||
            !Number.isFinite(minLng) ||
            !Number.isFinite(minLat) ||
            !Number.isFinite(maxLng) ||
            !Number.isFinite(maxLat)
        ) {
            console.error(
                "[ProMap Navigation] fitRoute: nije pronađena nijedna validna koordinata.",
                {
                    coordinateCount: coordinates.length,
                    first: coordinates[0],
                    last: coordinates[coordinates.length - 1],
                }
            );

            return false;
        }

        /*
         * Sprečava problem kada su start/end praktično
         * ista tačka i bounds imaju nultu širinu/visinu.
         */
        const lngSpan = maxLng - minLng;
        const latSpan = maxLat - minLat;

        const minSpan = 0.0001;

        if (lngSpan < minSpan) {
            const padding = minSpan / 2;

            minLng -= padding;
            maxLng += padding;
        }

        if (latSpan < minSpan) {
            const padding = minSpan / 2;

            minLat -= padding;
            maxLat += padding;
        }

        const bounds = [
            [minLng, minLat],
            [maxLng, maxLat],
        ];

        /*
         * Finalna zaštita pre MapLibre-a.
         */
        const allFinite = bounds.every(
            ([lng, lat]) =>
                Number.isFinite(lng) &&
                Number.isFinite(lat)
        );

        if (!allFinite) {
            console.error(
                "[ProMap Navigation] fitRoute: bounds sadrži NaN/Infinity.",
                bounds
            );

            return false;
        }

        console.info(
            "[ProMap Navigation] fitRoute:",
            {
                coordinateCount: coordinates.length,
                validCount,
                bounds,
            }
        );

        try {
            map.fitBounds(bounds, {
                padding: {
                    top: 100,
                    right: 60,
                    bottom: 180,
                    left: 60,
                },
                maxZoom: 15,
                duration: 700,
                essential: true,
            });

            return true;
        } catch (error) {
            console.error(
                "[ProMap Navigation] fitRoute MapLibre error:",
                error,
                {
                    bounds,
                    coordinateCount: coordinates.length,
                    validCount,
                }
            );

            return false;
        }
    }

    // ============================================================
    // GPS
    // ============================================================

    function centerGps() {
        const position = getCurrentGpsPosition();

        if (!position || !state.map) {
            showError("GPS trenutno nema dostupnu poziciju.");

            return;
        }

        state.liveFollow = true;
        followLivePosition(position, true);
    }

    function normalizedHeading(value) {
        const heading = Number(value);

        if (!Number.isFinite(heading)) {
            return null;
        }

        const normalized = heading % 360;
        return normalized < 0 ? normalized + 360 : normalized;
    }

    function effectiveHeading(position) {
        const heading = normalizedHeading(position?.heading ?? position?.coords?.heading);

        if (heading != null) {
            state.lastHeading = heading;
            return heading;
        }

        return state.lastHeading;
    }



    function followLivePosition(
        position,
        force = false,
    ) {
        if (!state.map || !position) {
            return;
        }

        if (state.mobileMode) {
            followMobilePosition(position, force);
            return;
        }

        const latitude = Number(
            position.latitude ??
            position.coords?.latitude,
        );

        const longitude = Number(
            position.longitude ??
            position.coords?.longitude,
        );

        if (
            !Number.isFinite(latitude) ||
            !Number.isFinite(longitude)
        ) {
            return;
        }

        const zoom = Math.max(
            16,
            state.map.getZoom() || 16,
        );

        const heading =
            effectiveHeading(position);

        const offsetMeters =
            zoom >= 17 ? 180 : 260;

        let targetLatitude = latitude;
        let targetLongitude = longitude;

        if (heading != null) {
            const radians =
                (heading * Math.PI) / 180;

            const latitudeOffset =
                (-Math.cos(radians) *
                    offsetMeters) /
                111320;

            const longitudeOffset =
                (Math.sin(radians) *
                    offsetMeters) /
                (111320 *
                    Math.max(
                        Math.cos(
                            (latitude * Math.PI) /
                            180,
                        ),
                        0.2,
                    ));

            targetLatitude += latitudeOffset;
            targetLongitude += longitudeOffset;
        } else {
            targetLatitude -= 0.0012;
        }

        state.map.easeTo({
            center: [
                targetLongitude,
                targetLatitude,
            ],
            zoom,
            duration: force ? 0 : 900,
            essential: true,
        });
    }

    // Driving camera for the MAUI app (TomTom-style): close zoom, tilted,
    // map rotated to the direction of travel, vehicle in the lower third.
    const MOBILE_FOLLOW_PITCH = 68;

    // TomTom-style zoom: close in town and before a turn, wider at highway speed
    // so the driver sees more road ahead.
    function mobileFollowZoom(latitude, longitude) {
        const speed = Number(state.mobileSpeedKph) || 0;
        // The tilted camera already shows road far ahead, so the zoom stays close:
        // the z14 maps keep enough detail up to ~18.
        let zoom = speed < 30 ? 17.6 : speed < 70 ? 17.1 : 16.5;

        const next = state.mobileNextManeuver;
        if (next && Number.isFinite(Number(next.latitude)) && Number.isFinite(Number(next.longitude))) {
            const toTurn = haversineMeters(latitude, longitude, Number(next.latitude), Number(next.longitude));
            if (toTurn < 250) {
                zoom = Math.max(zoom, 17.8);
            }
        }

        return zoom;
    }

    // Direction of the route where the truck is (TomTom snaps the view to the road):
    // bearing from the nearest route point to a point ~40 m further along.
    // Returns null when the truck is more than 60 m off the route.
    function routeBearingAt(latitude, longitude, aheadMeters = 40) {
        const route = state.routeCoordinates;

        if (!Array.isArray(route) || route.length < 2) {
            return null;
        }

        let nearest = 0;
        let nearestDistance = Infinity;

        for (let i = 0; i < route.length; i++) {
            const d = haversineMeters(latitude, longitude, route[i][0], route[i][1]);
            if (d < nearestDistance) {
                nearestDistance = d;
                nearest = i;
            }
        }

        if (nearestDistance > 60) {
            return null;
        }

        let ahead = nearest;
        let travelled = 0;
        while (ahead < route.length - 1 && travelled < aheadMeters) {
            travelled += haversineMeters(route[ahead][0], route[ahead][1], route[ahead + 1][0], route[ahead + 1][1]);
            ahead++;
        }

        if (ahead === nearest) {
            return null;
        }

        const toRad = Math.PI / 180;
        const [lat1, lon1] = route[nearest];
        const [lat2, lon2] = route[ahead];
        const dLon = (lon2 - lon1) * toRad;
        const y = Math.sin(dLon) * Math.cos(lat2 * toRad);
        const x = Math.cos(lat1 * toRad) * Math.sin(lat2 * toRad) -
            Math.sin(lat1 * toRad) * Math.cos(lat2 * toRad) * Math.cos(dLon);

        return (Math.atan2(y, x) / toRad + 360) % 360;
    }

    // Direction of the route at distance s along it: from the point at s to the point
    // aheadMeters further. Two binary searches instead of a pass over every route point
    // (this runs on every animation frame), and always on the pass the truck is on.
    function routeBearingAlong(s, aheadMeters = 25) {
        const cum = mobileRouteCumulative();
        if (!Number.isFinite(s) || !cum.length) {
            return null;
        }

        const total = cum[cum.length - 1];
        const from = mobileRoutePointAt(Math.min(s, total));
        const to = mobileRoutePointAt(Math.min(s + aheadMeters, total));
        if (haversineMeters(from.latitude, from.longitude, to.latitude, to.longitude) < 1) {
            return null;
        }

        const toRad = Math.PI / 180;
        const dLon = (to.longitude - from.longitude) * toRad;
        const y = Math.sin(dLon) * Math.cos(to.latitude * toRad);
        const x = Math.cos(from.latitude * toRad) * Math.sin(to.latitude * toRad) -
            Math.sin(from.latitude * toRad) * Math.cos(to.latitude * toRad) * Math.cos(dLon);
        return (Math.atan2(y, x) / toRad + 360) % 360;
    }

    // Heading for the driving view: the road's direction while on route (located near the
    // last known place on it), the GPS/derived heading otherwise.
    function mobileHeading(latitude, longitude, position) {
        const located = mobileLocateOnRoute(latitude, longitude);
        const onRoute = located && located.offsetMeters <= 60 ? routeBearingAlong(located.s, 40) : null;
        if (onRoute != null) {
            state.lastHeading = onRoute;
            return onRoute;
        }
        return effectiveHeading(position);
    }

    // Direction the route ARRIVES at a point (e.g. a maneuver): bearing from the
    // route point ~30 m before it to the route point nearest to it.
    function routeBearingArrivingAt(latitude, longitude) {
        const route = state.routeCoordinates;
        if (!Array.isArray(route) || route.length < 2) {
            return null;
        }
        let nearest = 0;
        let nearestDistance = Infinity;
        for (let i = 0; i < route.length; i++) {
            const d = haversineMeters(latitude, longitude, route[i][0], route[i][1]);
            if (d < nearestDistance) {
                nearestDistance = d;
                nearest = i;
            }
        }
        let before = nearest;
        let travelled = 0;
        while (before > 0 && travelled < 30) {
            travelled += haversineMeters(route[before - 1][0], route[before - 1][1], route[before][0], route[before][1]);
            before--;
        }
        if (before === nearest) {
            return null;
        }
        const toRad = Math.PI / 180;
        const [lat1, lon1] = route[before];
        const [lat2, lon2] = route[nearest];
        const dLon = (lon2 - lon1) * toRad;
        const y = Math.sin(dLon) * Math.cos(lat2 * toRad);
        const x = Math.cos(lat1 * toRad) * Math.sin(lat2 * toRad) -
            Math.sin(lat1 * toRad) * Math.cos(lat2 * toRad) * Math.cos(dLon);
        return (Math.atan2(y, x) / toRad + 360) % 360;
    }

    function samePoint(a, b) {
        return Boolean(a && b) &&
            Math.abs(a.latitude - b.latitude) < 1e-6 &&
            Math.abs(a.longitude - b.longitude) < 1e-6;
    }

    function routeSignature(payload) {
        const route = Array.isArray(payload?.route) ? payload.route : [];
        const first = route[0];
        const last = route[route.length - 1];
        return route.length === 0
            ? ""
            : `${route.length}:${first?.latitude},${first?.longitude}:${last?.latitude},${last?.longitude}`;
    }

    // A pan or pinch by the driver pauses following, like TomTom; recenter resumes it.
    function attachMobileCameraGestures() {
        if (!state.map || state.mobileGesturesAttached) {
            return;
        }

        state.mobileGesturesAttached = true;

        const pause = (event) => {
            if (event?.originalEvent) {
                pauseMobileFollow();
            }
        };

        // The camera moves every frame while following, which cancels MapLibre gesture

        // detection before dragstart fires; any touch on the map pauses following instead.

        const container = state.map.getCanvasContainer();

        // Only a real pan/pinch pauses (a plain tap must not freeze the camera), and
        // following resumes by itself after a few seconds, like TomTom.
        container.addEventListener("touchmove", () => pauseMobileFollow(), { passive: true });

        container.addEventListener("mousemove", (event) => { if (event.buttons) pauseMobileFollow(); });

        container.addEventListener("wheel", () => pauseMobileFollow(), { passive: true });

        state.map.on("dragstart", pause);
        state.map.on("zoomstart", pause);
        state.map.on("rotatestart", pause);

        window.proMapMobile = window.proMapMobile || {};
        // Diagnostics for the app/QA: where the truck is drawn and how far it is from the route.
        window.proMapMobile.truckState = () => {
            const shown = state.mobileShown;
            const onRoute = shown ? mobileLocateOnRoute(shown.latitude, shown.longitude) : null;
            return {
                shown,
                bearing: state.mobileBearing,
                follow: state.liveFollow,
                offsetFromRouteMeters: onRoute ? Math.round(onRoute.offsetMeters * 10) / 10 : null,
                anim: state.mobileAnim
                    ? { fromS: state.mobileAnim.from.s, toS: state.mobileAnim.to.s, duration: Math.round(state.mobileAnim.duration) }
                    : null,
            };
        };

        window.proMapMobile.recenter = () => resumeMobileFollow();

        // Whole route from above (the app's route overview); following resumes on recenter.
        window.proMapMobile.overview = () => {
            const route = state.routeCoordinates;
            if (!state.map || !Array.isArray(route) || route.length < 2) {
                return false;
            }

            state.liveFollow = false;
            clearTimeout(state.mobileFollowResumeTimer);
            let minLat = Infinity, minLon = Infinity, maxLat = -Infinity, maxLon = -Infinity;
            for (const [lat, lon] of route) {
                if (lat < minLat) minLat = lat;
                if (lat > maxLat) maxLat = lat;
                if (lon < minLon) minLon = lon;
                if (lon > maxLon) maxLon = lon;
            }

            const height = state.map.getContainer()?.clientHeight || 700;
            state.map.fitBounds([[minLon, minLat], [maxLon, maxLat]], {
                padding: { top: Math.round(height * 0.2), bottom: Math.round(height * 0.35), left: 40, right: 40 },
                pitch: 0,
                bearing: 0,
                duration: 800,
                essential: true,
            });
            return true;
        };
    }

    const MOBILE_FOLLOW_RESUME_MS = 8000;

    function pauseMobileFollow() {
        state.liveFollow = false;
        clearTimeout(state.mobileFollowResumeTimer);
        state.mobileFollowResumeTimer = setTimeout(resumeMobileFollow, MOBILE_FOLLOW_RESUME_MS);
    }

    function resumeMobileFollow() {
        clearTimeout(state.mobileFollowResumeTimer);
        state.mobileFollowResumeTimer = null;
        state.liveFollow = true;
        const position = state.currentPosition;
        if (position && state.map) {
            followMobilePosition(
                { latitude: position.latitude, longitude: position.longitude, heading: state.lastHeading },
                true,
            );
        }
        return true;
    }

    function followMobilePosition(position, force = false) {
        const latitude = Number(position.latitude ?? position.coords?.latitude);
        const longitude = Number(position.longitude ?? position.coords?.longitude);

        if (!Number.isFinite(latitude) || !Number.isFinite(longitude)) {
            return;
        }

        // Regular follow is driven frame by frame by the animator; only the first
        // framing and recenter use a one-off camera move.
        if (!force) {
            return;
        }

        const heading = mobileHeading(latitude, longitude, position);
        const height = state.map.getContainer()?.clientHeight || 700;

        state.map.easeTo({
            center: [longitude, latitude],
            zoom: mobileFollowZoom(latitude, longitude),
            pitch: MOBILE_FOLLOW_PITCH,
            bearing: heading ?? state.map.getBearing(),
            // Vehicle at ~65% of the height: enough road ahead to see the next turn.
            padding: { top: Math.round(height * 0.3), bottom: 0, left: 0, right: 0 },
            duration: force ? 600 : 900,
            essential: true,
        });
    }

    // ---- Live truck motion (TomTom-style) ----
    // The truck moves ALONG the route between fixes (no corner cutting) and its
    // heading follows the road, eased per frame so turns look natural.

    function mobileRouteCumulative() {
        const route = state.routeCoordinates;

        if (state.mobileCumFor === route && Array.isArray(state.mobileCum)) {
            return state.mobileCum;
        }

        const cum = new Array(route?.length || 0).fill(0);
        for (let i = 1; i < cum.length; i++) {
            cum[i] = cum[i - 1] + haversineMeters(route[i - 1][0], route[i - 1][1], route[i][0], route[i][1]);
        }

        state.mobileCumFor = route;
        state.mobileCum = cum;
        return cum;
    }

    // Where a fix sits on the route: distance along it (s), the snapped point and
    // the offset. Searches near the last known position first (cheap, and avoids
    // jumping to a parallel part of the route), then the whole route.
    function mobileLocateOnRoute(latitude, longitude) {
        const route = state.routeCoordinates;

        if (!Array.isArray(route) || route.length < 2) {
            return null;
        }

        const cum = mobileRouteCumulative();
        const k = Math.cos(latitude * Math.PI / 180);

        const search = (from, to) => {
            let best = null;
            for (let i = Math.max(0, from); i < Math.min(route.length - 1, to); i++) {
                const [aLat, aLon] = route[i];
                const [bLat, bLon] = route[i + 1];
                const bx = (bLon - aLon) * k, by = bLat - aLat;
                const px = (longitude - aLon) * k, py = latitude - aLat;
                const len = bx * bx + by * by;
                const t = len === 0 ? 0 : Math.max(0, Math.min(1, (px * bx + py * by) / len));
                const d = (px - bx * t) ** 2 + (py - by * t) ** 2;
                if (!best || d < best.d) {
                    best = { d, i, t, latitude: aLat + by * t, longitude: aLon + (bx * t) / k };
                }
            }
            return best;
        };

        const hint = state.mobileRouteIndex;
        let best = Number.isInteger(hint) ? search(hint - 20, hint + 200) : null;
        if (!best || Math.sqrt(best.d) * 111320 > 40) {
            best = search(0, route.length);
        }

        if (!best) {
            return null;
        }

        state.mobileRouteIndex = best.i;
        const segment = cum[best.i + 1] - cum[best.i];

        return {
            s: cum[best.i] + segment * best.t,
            latitude: best.latitude,
            longitude: best.longitude,
            offsetMeters: Math.sqrt(best.d) * 111320,
        };
    }

    function mobileRoutePointAt(s) {
        const route = state.routeCoordinates;
        const cum = mobileRouteCumulative();
        let lo = 0, hi = cum.length - 1;

        while (lo < hi - 1) {
            const mid = (lo + hi) >> 1;
            if (cum[mid] <= s) lo = mid; else hi = mid;
        }

        const span = cum[hi] - cum[lo];
        const t = span > 0 ? Math.max(0, Math.min(1, (s - cum[lo]) / span)) : 0;

        return {
            latitude: route[lo][0] + (route[hi][0] - route[lo][0]) * t,
            longitude: route[lo][1] + (route[hi][1] - route[lo][1]) * t,
        };
    }

    // Distance along the route of a shown position that has none yet (e.g. the
    // first fix after a page load), so the next glide can follow the route.
    function mobileRouteDistanceOf(point) {
        const located = mobileLocateOnRoute(point.latitude, point.longitude);
        return located && located.offsetMeters <= 40 ? located.s : null;
    }

    // Moves the truck (and the following camera) smoothly from where it is shown
    // to the new fix over the time between fixes, so it looks live, not jumpy.
    function mobileAnimateTo(latitude, longitude, position) {
        if (!state.map) {
            return;
        }

        const onRoute = mobileLocateOnRoute(latitude, longitude);
        const snapped = onRoute && onRoute.offsetMeters <= 40 ? onRoute : null;
        const target = snapped
            ? { latitude: snapped.latitude, longitude: snapped.longitude, s: snapped.s }
            : { latitude, longitude, s: null };

        // The same fix can arrive twice; it must not restart the glide or count
        // as a 2 ms interval.
        const last = state.mobileAnim?.to;
        if (last && haversineMeters(last.latitude, last.longitude, target.latitude, target.longitude) < 0.5) {
            return;
        }

        const now = performance.now();
        const interval = state.mobileLastFixAt ? now - state.mobileLastFixAt : 1000;
        state.mobileLastFixAt = now;
        // Fixes arrive unevenly (two in 0.3 s, then a 1.7 s gap); a smoothed interval
        // keeps every glide long enough to still be running when the next fix comes.
        state.mobileFixInterval = state.mobileFixInterval
            ? state.mobileFixInterval * 0.8 + Math.min(interval, 3000) * 0.2
            : 1000;

        const shown = state.mobileShown;
        const from = shown
            ? { latitude: shown.latitude, longitude: shown.longitude, s: shown.s ?? mobileRouteDistanceOf(shown) }
            : { ...target };
        const jump = haversineMeters(from.latitude, from.longitude, target.latitude, target.longitude);

        if (state.mobileBearing == null) {
            state.mobileBearing = mobileHeading(target.latitude, target.longitude, position) ?? 0;
        }

        state.mobileAnim = {
            from,
            to: target,
            gpsHeading: effectiveHeading(position),
            start: now,
            // Slightly longer than the gap between fixes keeps the motion continuous;
            // a big jump (new route, GPS reset) is shown at once.
            duration: jump > 300 ? 0 : Math.min(Math.max(state.mobileFixInterval * 1.3, 500), 3000),
        };

        if (!state.mobileAnimRunning) {
            state.mobileAnimRunning = true;
            requestAnimationFrame(mobileAnimFrame);
        }
    }

    function mobileAnimFrame(now) {
        const anim = state.mobileAnim;

        if (!anim || !state.map) {
            state.mobileAnimRunning = false;
            return;
        }

        const t = anim.duration === 0 ? 1 : Math.min(1, (now - anim.start) / anim.duration);
        const { from, to } = anim;
        let latitude;
        let longitude;
        let s = null;

        // Along the route when both ends are on it and the truck moves forward.
        if (from.s != null && to.s != null && to.s >= from.s && to.s - from.s < 400) {
            s = from.s + (to.s - from.s) * t;
            ({ latitude, longitude } = mobileRoutePointAt(s));
        } else {
            latitude = from.latitude + (to.latitude - from.latitude) * t;
            longitude = from.longitude + (to.longitude - from.longitude) * t;
        }

        // Heading: the road's direction just ahead (or GPS when off route), eased
        // so the truck and camera turn through a corner instead of snapping.
        const targetBearing = s != null
            ? routeBearingAlong(s, 25)
            : anim.gpsHeading;
        if (targetBearing != null) {
            const turn = ((targetBearing - state.mobileBearing + 540) % 360) - 180;
            state.mobileBearing = (state.mobileBearing + turn * 0.12 + 360) % 360;
        }
        const bearing = state.mobileBearing;

        state.mobileShown = { latitude, longitude, s };
        state.gpsMarker?.setLngLat([longitude, latitude]);
        state.gpsMarker?.setRotation?.(bearing);

        if (state.liveFollow) {
            const currentZoom = state.map.getZoom();
            const height = state.map.getContainer()?.clientHeight || 700;

            state.map.jumpTo({
                center: [longitude, latitude],
                bearing,
                pitch: MOBILE_FOLLOW_PITCH,
                // Ease towards the speed/turn zoom instead of snapping to it.
                zoom: currentZoom + (mobileFollowZoom(latitude, longitude) - currentZoom) * 0.05,
                padding: { top: Math.round(height * 0.3), bottom: 0, left: 0, right: 0 },
            });
        }

        // Keep running briefly after arriving so the heading finishes easing.
        if (t < 1 || Math.abs(((targetBearing ?? bearing) - bearing + 540) % 360 - 180) > 0.5) {
            requestAnimationFrame(mobileAnimFrame);
        } else {
            state.mobileAnimRunning = false;
        }
    }

    const MANEUVER_ARROW_ROTATION = {
        "left": -90, "turn-left": -90,
        "right": 90, "turn-right": 90,
        "slight-left": -45, "slight-right": 45,
        "sharp-left": -135, "sharp-right": 135,
        "u-turn": 180, "uturn": 180,
    };

    // Marker at the next turn so the driver sees where the maneuver happens.
    function updateMobileManeuverMarker(maneuver) {
        const maplibregl = window.maplibregl;

        if (!maplibregl || !state.map) {
            return;
        }

        const latitude = Number(maneuver?.latitude);
        const longitude = Number(maneuver?.longitude);

        if (!Number.isFinite(latitude) || !Number.isFinite(longitude) || (latitude === 0 && longitude === 0)) {
            state.mobileManeuverMarker?.remove();
            state.mobileManeuverMarker = null;
            return;
        }

        const type = String(maneuver?.type || "").toLowerCase();

        // Only real turns get a marker (TomTom does not mark "keep straight").
        if (type === "continue" || type === "depart" || type === "straight") {
            state.mobileManeuverMarker?.remove();
            state.mobileManeuverMarker = null;
            return;
        }

        const rotation = MANEUVER_ARROW_ROTATION[type] ?? 0;
        const arrive = type === "arrive" || type === "destination";

        if (!state.mobileManeuverMarker) {
            const element = document.createElement("div");
            element.className = "pm-mobile-maneuver-marker";
            element.innerHTML =
                '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 3 5 11h4.5v10h5V11H19z"/></svg>';
            state.mobileManeuverMarker = new maplibregl.Marker({
                element,
                anchor: "center",
                rotationAlignment: "map",
                pitchAlignment: "map",
            })
                .setLngLat([longitude, latitude])
                .addTo(state.map);
        }

        const element = state.mobileManeuverMarker.getElement();
        const markerKey = `${latitude},${longitude},${type}`;
        if (state.mobileManeuverMarkerKey === markerKey) {
            return;
        }
        state.mobileManeuverMarkerKey = markerKey;
        element.classList.toggle("is-arrive", arrive);
        // The marker lies on the map (north-relative), so the arrow is the arrival
        // direction of the route plus the turn angle.
        // Exactly where the road goes after the turn; the type-based angle is the fallback.
        // Short look-ahead: a second turn right after this one must not bend the arrow.
        const leaving = routeBearingAt(latitude, longitude, 15);
        const arrival = routeBearingArrivingAt(latitude, longitude) ?? state.lastHeading ?? 0;
        const arrowBearing = leaving ?? arrival + rotation;
        element.querySelector("svg").style.transform = `rotate(${arrive ? 0 : arrowBearing}deg)`;
        state.mobileManeuverMarker.setLngLat([longitude, latitude]);
    }

    function createGpsMarker(
        latitude,
        longitude,
    ) {
        const maplibregl =
            window.maplibregl;

        if (
            !maplibregl ||
            !state.map
        ) {
            return null;
        }

        const element =
            document.createElement("div");

        element.className =
            "promap-gps-marker";

        element.innerHTML =
            '<span class="promap-gps-marker-core"></span>';

        // In the app the vehicle is a navigation arrow turned with the heading. It faces the
        // screen (pitchAlignment "viewport"): a shape lying flat on the map was squashed
        // into a thin bar by the 68 degree camera tilt.
        if (state.mobileMode) {
            element.className = "pm-mobile-truck-marker";
            element.innerHTML =
                '<svg viewBox="0 0 64 64" aria-hidden="true">' +
                '<circle class="halo" cx="32" cy="34" r="26"/>' +
                '<path class="arrow" d="M32 6 L52 54 L32 43 L12 54 Z"/>' +
                '</svg>';

            return new maplibregl.Marker({
                element,
                anchor: "center",
                rotationAlignment: "map",
                pitchAlignment: "viewport",
            })
                .setLngLat([longitude, latitude])
                .addTo(state.map);
        }

        return new maplibregl.Marker({
            element,
            anchor: "center",
        })
            .setLngLat([
                longitude,
                latitude,
            ])
            .addTo(state.map);
    }


    function updateGpsMarker(position) {
        if (!state.map) {
            return;
        }

        const latitude = Number(
            position?.latitude ??
            position?.coords?.latitude,
        );

        const longitude = Number(
            position?.longitude ??
            position?.coords?.longitude,
        );

        if (
            !Number.isFinite(latitude) ||
            !Number.isFinite(longitude)
        ) {
            return;
        }

        // A dot created before the app's first payload is swapped for the truck.
        if (
            state.mobileMode &&
            state.gpsMarker &&
            !state.gpsMarker.getElement()?.classList.contains("pm-mobile-truck-marker")
        ) {
            state.gpsMarker.remove();
            state.gpsMarker = null;
        }

        if (!state.gpsMarker) {
            state.gpsMarker =
                createGpsMarker(
                    latitude,
                    longitude,
                );
        } else if (
            !state.mobileMode &&
            typeof state.gpsMarker.setLngLat === "function"
        ) {
            state.gpsMarker.setLngLat([
                longitude,
                latitude,
            ]);
        }

        // In the app the truck glides to each new fix (and the camera with it)
        // instead of jumping; this also runs while following is paused.
        if (state.mobileMode) {
            mobileAnimateTo(latitude, longitude, position);
        }

        const speed = Number(
            position?.speed ??
            position?.coords?.speed,
        );

        const accuracy = Number(
            position?.accuracy ??
            position?.coords?.accuracy,
        );

        setGpsStatus("ON", "ready");

        setText(
            "liveChip",
            "GPS ON",
        );

        setText(
            "liveSpeed",
            Number.isFinite(speed)
                ? `${Math.round(speed * 3.6)} km/h`
                : "—",
        );

        setText(
            "liveAccuracy",
            Number.isFinite(accuracy)
                ? `±${Math.round(accuracy)} m`
                : "—",
        );

        setText(
            "livePosition",
            `${latitude.toFixed(6)}, ${longitude.toFixed(6)}`,
        );

        const offRoute =
            distanceToRouteMeters(
                latitude,
                longitude,
            );

        state.offRouteFixes =
            offRoute != null && offRoute > OFF_ROUTE_METERS
                ? (state.offRouteFixes || 0) + 1
                : 0;

        const isOffRoute = state.offRouteFixes >= OFF_ROUTE_FIXES;

        setText(
            "liveOffRoute",
            offRoute == null
                ? "—"
                : isOffRoute
                    ? `DA · ${Math.round(offRoute)} m`
                    : "NE",
        );

        updateNextInstruction({
            latitude,
            longitude,
            accuracy,
            speed,

            heading: Number(
                position?.heading ??
                position?.coords?.heading,
            ),

            timestamp:
                position?.timestamp ??
                position?.coords?.timestamp,
        });

        if (
            state.live &&
            state.liveFollow
        ) {
            followLivePosition({
                latitude,
                longitude,
                heading: Number(
                    position?.heading ??
                    position?.coords?.heading,
                ),
            });
        }

        if (
            !state.mobileMode &&
            state.live &&
            state.routeResponse &&
            isOffRoute &&
            Date.now() -
            state.lastRerouteAt >
            REROUTE_COOLDOWN_MS
        ) {
            state.offRouteFixes = 0;
            state.lastRerouteAt =
                Date.now();

            state.start = {
                latitude,
                longitude,
                label:
                    "Trenutna GPS lokacija",
            };

            if ($("navStart")) {
                $("navStart").value =
                    `${latitude.toFixed(6)}, ${longitude.toFixed(6)}`;
            }

            setText(
                "navStartResolved",
                "Trenutna GPS lokacija",
            );

            void calculateRoute({
                silent: true,
            });
        }
    }

    function gpsErrorMessage(error) {
        switch (error?.code) {
            case 1:
                return "GPS dozvola je odbijena.";
            case 2:
                return "GPS lokacija trenutno nije dostupna.";
            case 3:
                return "GPS zahtev je istekao.";
            default:
                return "Greška pri čitanju GPS lokacije.";
        }
    }

    async function startLiveNavigation() {
        if (!window.ProMap.Gps?.isSupported?.()) {
            showError("Browser ne podržava GPS geolokaciju.");

            return;
        }

        if (!state.routeResponse) {
            const ok = await calculateRoute();

            if (!ok || !state.routeResponse) {
                showError("Ruta nije izračunata. Prvo izračunaj rutu.");

                return;
            }
        }

        window.ProMap.Gps.stop();

        state.live = true;

        state.liveFollow = true;

        state.lastRerouteAt = 0;
        state.lastHeading = null;

        setHidden("startLiveNavigation", true);

        setHidden("stopLiveNavigation", false);

        setGpsStatus("STARTING", "warning");

        setText("liveChip", "GPS STARTING");

        if (state.routeCoordinates.length) {
            fitRoute();
        }

        window.ProMap.Gps.start({
            enableHighAccuracy: true,

            maximumAge: 2000,

            timeout: 15000,

            onPosition: updateGpsMarker,

            onError: (error) => {
                console.warn("[ProMap Navigation] GPS error:", error);

                showError(gpsErrorMessage(error));

                setGpsStatus("ERROR", "danger");

                setText("liveChip", "GPS ERROR");
            },
        });
    }

    function stopLiveNavigation() {
        window.ProMap.Gps?.stop?.();

        state.live = false;

        state.liveFollow = true;
        state.lastHeading = null;

        setHidden("startLiveNavigation", false);

        setHidden("stopLiveNavigation", true);

        setGpsStatus("OFF");

        setText("liveChip", "GPS OFF");

        setText("liveSpeed", "0 km/h");

        setText("liveAccuracy", "—");

        setText("liveOffRoute", "NE");

        setText("livePosition", "Lokacija nije aktivna");
    }


    async function useCurrentLocation() {
        if (!window.ProMap.Gps?.isSupported?.()) {
            showError(
                "Browser ne podržava GPS geolokaciju.",
            );

            setGpsStatus("ERROR", "danger");

            return;
        }

        setGpsStatus(
            "LOCATING",
            "warning",
        );

        try {
            const position =
                await window.ProMap.Gps.getCurrentPosition({
                    enableHighAccuracy: true,
                    maximumAge: 0,
                    timeout: 15000,
                });

            const point = {
                latitude: Number(position.latitude),
                longitude: Number(position.longitude),
                label: "Moja trenutna lokacija",
            };

            if (
                !Number.isFinite(point.latitude) ||
                !Number.isFinite(point.longitude)
            ) {
                throw new Error(
                    "GPS je vratio nevalidne koordinate.",
                );
            }

            setStart(point);

            if ($("navStart")) {
                $("navStart").value =
                    `${point.latitude.toFixed(6)}, ${point.longitude.toFixed(6)}`;
            }

            updateGpsMarker(position);

            setGpsStatus(
                "READY",
                "ready",
            );

            setText(
                "liveChip",
                "GPS READY",
            );

            if (
                state.map &&
                typeof state.map.flyTo === "function"
            ) {
                state.map.flyTo({
                    center: [
                        point.longitude,
                        point.latitude,
                    ],

                    zoom: 14,

                    duration: 700,

                    essential: true,
                });
            }

            showError("");

        } catch (error) {
            console.warn(
                "[ProMap Navigation] useCurrentLocation GPS error:",
                error,
            );

            showError(
                gpsErrorMessage(error),
            );

            setGpsStatus(
                "ERROR",
                "danger",
            );
        }
    }
    // ============================================================
    // MAP TABS
    // ============================================================

    function setMapMode(mode) {
        const ids = {
            route: "mapRouteTab",

            restrictions: "mapRestrictionsTab",

            gps: "mapGpsTab",
        };

        Object.values(ids).forEach((id) => $(id)?.classList.remove("active"));

        $(ids[mode])?.classList.add("active");

        if (mode === "route") {
            fitRoute();
            return;
        }

        if (mode === "restrictions") {
            const warnings = $("warningsCard");

            if (warnings && !warnings.hidden) {
                warnings.scrollIntoView({
                    behavior: "smooth",
                    block: "nearest",
                });
            } else {
                showError("Izabrana ruta nema aktivna upozorenja.");
            }

            return;
        }

        if (mode === "gps") {
            if (getCurrentGpsPosition()) {
                centerGps();
            } else if (!state.live) {
                void startLiveNavigation();
            }
        }
    }

    // ============================================================
    // EVENTS
    // ============================================================

    function bindEvents() {
        $("calcRoute")?.addEventListener("click", () => void calculateRoute());

        $("swapPoints")?.addEventListener("click", swapPoints);

        $("truckMode")?.addEventListener("click", () => setProfile("truck"));

        $("carMode")?.addEventListener("click", () => setProfile("car"));

        $("truckPreset")?.addEventListener("change", (event) => {
            applyPreset(event.target.value);
        });

        $("useCurrentLocation")?.addEventListener("click", useCurrentLocation);

        $("fitRoute")?.addEventListener("click", fitRoute);

        $("centerGps")?.addEventListener("click", centerGps);

        $("pickStart")?.addEventListener("click", () => activateMapPick("start"));

        $("pickEnd")?.addEventListener("click", () =>
            activateMapPick("destination"),
        );

        $("startLiveNavigation")?.addEventListener(
            "click",
            () => void startLiveNavigation(),
        );

        $("stopLiveNavigation")?.addEventListener("click", stopLiveNavigation);

        $("mapRouteTab")?.addEventListener("click", () => setMapMode("route"));

        $("mapRestrictionsTab")?.addEventListener("click", () =>
            setMapMode("restrictions"),
        );

        $("mapGpsTab")?.addEventListener("click", () => setMapMode("gps"));

        $("navStart")?.addEventListener("input", () => scheduleGeocode("start"));

        $("navEnd")?.addEventListener("input", () => scheduleGeocode("end"));

        $("navStart")?.addEventListener("keydown", async (event) => {
            if (event.key !== "Enter") {
                return;
            }

            event.preventDefault();

            try {
                await resolveInput("start");
            } catch (error) {
                showError(error?.message || "Start nije moguće pronaći.");
            }
        });

        $("navEnd")?.addEventListener("keydown", async (event) => {
            if (event.key !== "Enter") {
                return;
            }

            event.preventDefault();

            try {
                await resolveInput("end");
            } catch (error) {
                showError(error?.message || "Odredište nije moguće pronaći.");
            }
        });

        document.addEventListener("click", (event) => {
            if (!event.target.closest(".nav-input-wrapper")) {
                clearSuggestions("start");

                clearSuggestions("end");
            }
        });

        window.addEventListener("resize", () => {
            if (
                state.map &&
                typeof state.map.resize === "function"
            ) {
                state.map.resize();
            }

            if (
                state.localMap?.map &&
                state.localMap.map !== state.map &&
                typeof state.localMap.map.resize === "function"
            ) {
                state.localMap.map.resize();
            }

            if (state.localMap?.visible) {
                scheduleLocalMapBackgroundSync();
            }
        });
    }

    // ============================================================
    // DEFAULTS / INIT
    // ============================================================

    function initializeDefaults() {
        // Demo route (Beograd -> Novi Sad) is opt-in: /navigation?demo=1.
        // Otherwise start and destination stay empty until the user picks them
        // (or the mobile shell pushes them).
        const useDemoDefaults =
            new URLSearchParams(window.location.search).get("demo") === "1";

        if (useDemoDefaults) {
            if ($("navStart")) {
                $("navStart").value = $("navStart").value.trim() || DEFAULTS.start.label;
            }

            if ($("navEnd")) {
                $("navEnd").value =
                    $("navEnd").value.trim() || DEFAULTS.destination.label;
            }

            setStart(DEFAULTS.start);

            setDestination(DEFAULTS.destination);
        }

        applyPreset($("truckPreset")?.value || "40t");

        setProfile("truck");

        setGpsStatus("OFF");

        setText("engineHeader", "POSTGIS");

        setText("summaryEngine", "—");

        setText("diagnosticEngine", "—");

        setText("diagnosticGraph", "—");

        setText("diagnosticStates", "—");

        setText("diagnosticFallback", "—");

        setText("engineFooter", "OSM · PMTiles · Local");

        setText("liveChip", "GPS OFF");

        setText("liveSpeed", "0 km/h");

        setText("liveAccuracy", "—");

        setText("liveOffRoute", "NE");

        setText("livePosition", "Lokacija nije aktivna");

        setHidden("startLiveNavigation", false);

        setHidden("stopLiveNavigation", true);

        if ($("startLiveNavigation")) {
            $("startLiveNavigation").disabled = true;
        }
    }


    async function init() {
        /*
         * Prvo pripremamo UI i evente.
         * Zatim eksplicitno čekamo MapLibre.
         */
        initializeDefaults();

        bindEvents();

        const mapReady = await initializeMap();

        if (!mapReady) {
            console.error(
                "[ProMap Navigation] Initialization stopped: MapLibre nije spreman.",
            );

            return;
        }

        /*
         * MapLibre je sada sigurno dostupan.
         * Tek sada radimo finalni resize/sync.
         */
        window.setTimeout(() => {
            if (
                state.map &&
                typeof state.map.resize ===
                "function"
            ) {
                state.map.resize();
            }

            if (
                state.localMap?.map &&
                state.localMap.map !== state.map &&
                typeof state.localMap.map.resize ===
                "function"
            ) {
                state.localMap.map.resize();
            }

            if (
                state.localMap?.visible
            ) {
                scheduleLocalMapBackgroundSync();
            }
        }, 250);
    }



    ensureMobileBridge();

    if (document.readyState === "loading") {
        document.addEventListener(
            "DOMContentLoaded",
            () => {
                void init();
            },
            {
                once: true,
            },
        );
    } else {
        void init();
    }
})();
