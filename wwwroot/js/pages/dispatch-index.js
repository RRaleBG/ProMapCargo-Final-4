(() => {
    "use strict";

    // Command Center from the database: KPI (/api/dispatch/overview), the fleet list and map
    // (/api/dispatch/vehicles, every 15 s: iTrack links and phone GPS) and, for the chosen
    // vehicle, its data and the path of the last 12 hours (/api/dispatch/vehicles/{id}/track).

    const $ = id => document.getElementById(id);
    const REFRESH_MS = 15000;
    const TRACK_HOURS = 12;

    const MOTION = {
        moving: ["green", "VOZI", "#10b981"],
        stopped: ["yellow", "STOJI", "#f59e0b"],
        offline: ["red", "BEZ SIGNALA", "#94a3b8"]
    };

    const state = {
        map: null,
        markers: new Map(),
        track: null,
        vehicles: [],
        selectedId: null,
        fitted: false
    };

    function escapeHtml(value) {
        return String(value ?? "")
            .replaceAll("&", "&amp;")
            .replaceAll("<", "&lt;")
            .replaceAll(">", "&gt;")
            .replaceAll('"', "&quot;")
            .replaceAll("'", "&#039;");
    }

    function setText(id, value) {
        const element = $(id);
        if (element) element.textContent = value;
    }

    const number = (value, digits = 0) => value == null ? null
        : Number(value).toLocaleString("sr-Latn-RS", { minimumFractionDigits: digits, maximumFractionDigits: digits });

    function dateTime(iso) {
        return iso ? new Date(iso).toLocaleString("sr-Latn-RS", { day: "2-digit", month: "2-digit", year: "numeric", hour: "2-digit", minute: "2-digit", second: "2-digit" }) : "—";
    }

    function ago(iso) {
        if (!iso) return "—";
        const minutes = Math.max(0, Math.round((Date.now() - new Date(iso).getTime()) / 60000));
        if (minutes < 1) return "upravo";
        if (minutes < 60) return `pre ${minutes} min`;
        if (minutes < 1440) return `pre ${Math.round(minutes / 60)} h`;
        return `pre ${Math.round(minutes / 1440)} d`;
    }

    // ---- Map ----

    function initMap() {
        const element = $("dispatchMap");
        if (!element || !window.L || state.map) return;

        state.map = L.map(element, {
            zoomControl: true,
            preferCanvas: true,
            minZoom: 3,
            maxZoom: 19,
            zoomSnap: 0.25,
            zoomDelta: 0.5,
            wheelPxPerZoomLevel: 90,
            attributionControl: true
        }).setView([44.9, 20.5], 7);

        L.control.scale({ imperial: false, position: "bottomleft" }).addTo(state.map);
        const archive = element.getAttribute("data-map-archive") || "/maps/europe.pmtiles";
        void window.ProMap?.MapLayers?.attachToLeaflet(state.map, { archiveUrl: archive }).catch(console.error);
        setTimeout(() => state.map.invalidateSize(), 150);
    }

    function vehicleIcon(vehicle, selected) {
        const [, , color] = MOTION[vehicle.motion] || MOTION.offline;
        const size = selected ? 34 : 26;
        // Driving: an arrow along the heading; otherwise a dot.
        const shape = vehicle.motion === "moving" && vehicle.bearing != null
            ? `<svg viewBox="0 0 24 24" width="${size}" height="${size}" style="transform:rotate(${Math.round(vehicle.bearing)}deg)"><path d="M12 2 20 21 12 16 4 21Z" fill="${color}" stroke="#04201b" stroke-width="1.5"/></svg>`
            : `<svg viewBox="0 0 24 24" width="${size}" height="${size}"><circle cx="12" cy="12" r="8" fill="${color}" stroke="${selected ? "#ecfdf5" : "#04201b"}" stroke-width="2"/></svg>`;
        return L.divIcon({ className: `pm-telematics-marker${selected ? " is-selected" : ""}`, html: shape, iconSize: [size, size], iconAnchor: [size / 2, size / 2] });
    }

    function renderMarkers() {
        if (!state.map) return;
        const seen = new Set();
        state.vehicles.filter(v => v.latitude != null && v.longitude != null).forEach(vehicle => {
            seen.add(vehicle.id);
            const selected = vehicle.id === state.selectedId;
            let marker = state.markers.get(vehicle.id);
            if (!marker) {
                marker = L.marker([vehicle.latitude, vehicle.longitude], { keyboard: true, title: vehicle.registration }).addTo(state.map);
                marker.bindTooltip(escapeHtml(vehicle.registration), { direction: "top", offset: [0, -14] });
                marker.on("click", () => selectVehicle(vehicle.id));
                state.markers.set(vehicle.id, marker);
            }
            marker.setLatLng([vehicle.latitude, vehicle.longitude]);
            marker.setIcon(vehicleIcon(vehicle, selected));
            marker.setZIndexOffset(selected ? 1000 : 0);
        });

        for (const [id, marker] of state.markers) {
            if (!seen.has(id)) {
                marker.remove();
                state.markers.delete(id);
            }
        }

        setText("mapFleetCount", String(state.markers.size));
        if (!state.fitted && state.markers.size > 0) {
            fitMap();
            state.fitted = true;
        }
    }

    function fitMap() {
        if (!state.map || state.markers.size === 0) return;
        const bounds = L.latLngBounds([...state.markers.values()].map(marker => marker.getLatLng()));
        state.map.fitBounds(bounds, { padding: [40, 40], maxZoom: 13 });
    }

    async function drawTrack(vehicleId) {
        if (!state.map) return;
        try {
            const response = await fetch(`/api/dispatch/vehicles/${encodeURIComponent(vehicleId)}/track?hours=${TRACK_HOURS}`, { headers: { "Accept": "application/json" }, credentials: "same-origin" });
            if (!response.ok || vehicleId !== state.selectedId) return;
            const points = (await response.json()).map(p => [p.lat, p.lon]);
            state.track?.remove();
            state.track = points.length > 1
                ? L.polyline(points, { color: "#38bdf8", weight: 4, opacity: 0.85, lineJoin: "round" }).addTo(state.map)
                : null;
        } catch (error) {
            console.warn("Putanja nije učitana:", error);
        }
    }

    // ---- Vehicle list and details ----

    function renderList() {
        const list = $("dispatchVehicleList");
        if (!list) return;
        list.innerHTML = state.vehicles.map(vehicle => {
            const [color, label] = MOTION[vehicle.motion] || MOTION.offline;
            const speed = vehicle.speedKmh != null ? `${number(vehicle.speedKmh)} km/h` : "—";
            return `
                <button type="button" class="pm-dispatch-vehicle${vehicle.id === state.selectedId ? " is-selected" : ""}" data-vehicle="${escapeHtml(vehicle.id)}" role="listitem">
                    <span class="pm-dispatch-vehicle-top">
                        <strong>${escapeHtml(vehicle.registration)}</strong>
                        <span class="pm-dispatch-trip-status ${color}">${label}</span>
                    </span>
                    <span class="pm-dispatch-vehicle-meta">${escapeHtml(vehicle.driver || "Vozač nije dodeljen")}</span>
                    <span class="pm-dispatch-vehicle-meta">${speed} · ${escapeHtml(vehicle.address || (vehicle.latitude != null ? "pozicija poznata" : "bez pozicije"))} · ${ago(vehicle.fixAt)}</span>
                </button>`;
        }).join("") || '<div class="pm-dispatch-empty">Nema vozila. Dodajte vozilo ručno ili preko <a href="/vehicles/itrack">iTrack linka</a>.</div>';
    }

    function renderDetail() {
        const panel = $("dispatchVehicleDetail");
        const list = $("dispatchVehicleList");
        const vehicle = state.vehicles.find(v => v.id === state.selectedId);
        if (!panel || !list) return;
        if (!vehicle) {
            panel.hidden = true;
            list.hidden = false;
            return;
        }

        const [color, label] = MOTION[vehicle.motion] || MOTION.offline;
        const liters = value => value != null ? `${number(value, 2)} l` : "—";
        const rows = [
            ["Registarska oznaka", vehicle.registration],
            ["Vozač", vehicle.driver || "Nije dodeljen"],
            ["Lokacija", vehicle.address || "—"],
            ["Koordinate", vehicle.latitude != null ? `${vehicle.latitude.toFixed(5)}, ${vehicle.longitude.toFixed(5)}` : "—"],
            ["Brzina", vehicle.speedKmh != null ? `${number(vehicle.speedKmh)} km/h` : "—"],
            ["Datum i vreme", vehicle.fixAt ? `${dateTime(vehicle.fixAt)} (${ago(vehicle.fixAt)})` : "—"],
            ["Kilometraža (FMS)", vehicle.odometerKm != null ? `${number(vehicle.odometerKm, vehicle.source === "iTrack" ? 2 : 0)} km` : "—"],
            ["Napon akumulatora", vehicle.batteryVoltage != null ? `${number(vehicle.batteryVoltage, 2)} V` : "—"],
            ["Nivo goriva 1", liters(vehicle.fuel1Liters)],
            ["Nivo goriva 2", liters(vehicle.fuel2Liters)],
            ["Ukupno gorivo", liters(vehicle.fuelTotalLiters)]
        ];

        panel.innerHTML = `
            <div class="pm-dispatch-detail-head">
                <button type="button" class="pm-dispatch-small-btn pm-btn" data-back>← Sva vozila</button>
                <span class="pm-dispatch-trip-status ${color}">${label}</span>
            </div>
            <div class="pm-dispatch-detail-title">${escapeHtml(vehicle.registration)}</div>
            ${vehicle.description ? `<div class="pm-dispatch-detail-sub">${escapeHtml(vehicle.description)}</div>` : ""}
            <dl class="pm-dispatch-detail-grid">
                ${rows.map(([name, value]) => `<dt>${name}</dt><dd>${escapeHtml(value)}</dd>`).join("")}
            </dl>
            <div class="pm-dispatch-detail-foot">
                <span>${vehicle.source ? `Izvor: ${escapeHtml(vehicle.source)} · putanja ${TRACK_HOURS} h` : "Nema podataka o poziciji"}</span>
                <a class="pm-dispatch-small-btn pm-btn" href="/vehicles/details/${encodeURIComponent(vehicle.id)}">Karton vozila</a>
            </div>`;
        list.hidden = true;
        panel.hidden = false;
    }

    function selectVehicle(id) {
        state.selectedId = id;
        const vehicle = state.vehicles.find(v => v.id === id);
        renderList();
        renderDetail();
        renderMarkers();
        if (vehicle?.latitude != null && state.map) {
            state.map.setView([vehicle.latitude, vehicle.longitude], Math.max(state.map.getZoom(), 15), { animate: true });
        }
        drawTrack(id);
    }

    function clearSelection() {
        state.selectedId = null;
        state.track?.remove();
        state.track = null;
        renderList();
        renderDetail();
        renderMarkers();
        fitMap();
    }

    // ---- Data ----

    async function loadKpi() {
        try {
            const response = await ProMapCargo.initialData.fetch("/api/dispatch/overview", { headers: { "Accept": "application/json" }, credentials: "same-origin" });
            if (!response.ok) return;
            const { kpi } = await response.json();
            setText("kpiActiveTrips", kpi.activeTrips);
            setText("kpiDispatchers", kpi.dispatchers);
            setText("kpiDispatchersMeta", `${kpi.dispatchersOnline} trenutno online`);
            setText("kpiVehicles", kpi.vehicles);
            setText("kpiDelays", kpi.delays);
            setText("kpiBorders", kpi.borders);
            setText("kpiIncidents", kpi.incidents);
        } catch (error) {
            console.warn("KPI nisu učitani:", error);
        }
    }

    async function loadVehicles() {
        try {
            const response = await fetch("/api/dispatch/vehicles", { headers: { "Accept": "application/json" }, credentials: "same-origin" });
            if (response.status === 401) throw new Error("Prijavite se da biste videli vozila.");
            if (!response.ok) throw new Error(`Vozila nisu učitana (${response.status}).`);
            state.vehicles = await response.json();
            setText("dispatchSync", `Ažurirano ${new Date().toLocaleTimeString("sr-Latn-RS", { hour: "2-digit", minute: "2-digit", second: "2-digit" })}`);
            renderList();
            renderDetail();
            renderMarkers();
            if (state.selectedId) drawTrack(state.selectedId);
        } catch (error) {
            const list = $("dispatchVehicleList");
            if (list) list.innerHTML = `<div class="pm-dispatch-empty">${escapeHtml(error.message)}</div>`;
        }
    }

    function bindEvents() {
        $("dispatchFitMap")?.addEventListener("click", fitMap);
        $("dispatchRefresh")?.addEventListener("click", () => {
            loadKpi();
            loadVehicles();
        });
        $("dispatchVehicleList")?.addEventListener("click", event => {
            const item = event.target.closest("[data-vehicle]");
            if (item) selectVehicle(item.dataset.vehicle);
        });
        $("dispatchVehicleDetail")?.addEventListener("click", event => {
            if (event.target.closest("[data-back]")) clearSelection();
        });
        document.addEventListener("keydown", event => {
            if (event.key === "Escape" && state.selectedId) clearSelection();
        });
    }

    function initialize() {
        initMap();
        bindEvents();
        loadKpi();
        loadVehicles();
        window.setInterval(() => {
            if (!document.hidden) loadVehicles();
        }, REFRESH_MS);
        document.addEventListener("visibilitychange", () => {
            if (!document.hidden) loadVehicles();
        });
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initialize, { once: true });
    } else {
        initialize();
    }
})();
