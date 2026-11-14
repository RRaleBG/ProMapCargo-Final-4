(() => {
    "use strict";

    // Dispečing. The map is the page; one panel on the right holds the vehicle list, where the
    // chosen vehicle opens downwards with its details. The server renders the panel
    // (Pages/Dispatch/_Dispatch*.cshtml); this script only:
    // - draws the map from the positions the server put into the page,
    // - asks the server for the same HTML again (?handler=Live) every 15 s and on a choice,
    // - moves a vehicle at once when a phone sends a position (SignalR),
    // - filters the list, draws the 12-hour path of the chosen vehicle, hides/shows the panel.

    const root = document.querySelector('[data-module="dispatch"]');
    if (!root) return;

    const $ = id => document.getElementById(id);
    const REFRESH_MS = 15000;
    const TRACK_HOURS = 12;
    const PANEL_KEY = "promap.dispatch.panelHidden";
    const COLORS = { moving: "#10b981", stopped: "#f59e0b", offline: "#94a3b8" };

    const state = {
        map: null,
        markers: new Map(),
        positions: [],
        track: null,
        trackFor: null,
        selectedId: root.dataset.selected || null,
        filter: "all",
        fitted: false,
        loading: null,
        kept: new Map(),
        reveal: false
    };

    const escapeHtml = value => String(value ?? "").replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#039;" }[c]));

    // ---- Server HTML ----

    function readPositions(scope) {
        const element = scope.querySelector('script[data-slot="positions"]');
        try {
            return element ? JSON.parse(element.textContent || "[]") : [];
        } catch {
            return [];
        }
    }

    function applySlots(html) {
        const doc = new DOMParser().parseFromString(`<div>${html}</div>`, "text/html");
        // Sections the dispatcher opened or closed (sensors, trips, alerts) stay as he left them.
        root.querySelectorAll("details[data-keep]").forEach(item => state.kept.set(item.dataset.keep, item.open));
        ["kpi", "list", "side", "updated"].forEach(name => {
            const incoming = doc.querySelector(`[data-slot="${name}"]`);
            const target = root.querySelector(`[data-slot="${name}"]`);
            if (incoming && target) target.innerHTML = incoming.innerHTML;
        });
        root.querySelectorAll("details[data-keep]").forEach(item => {
            if (state.kept.has(item.dataset.keep)) item.open = state.kept.get(item.dataset.keep);
        });
        state.positions = readPositions(doc);
        window.lucide?.createIcons?.();
        setFilter(state.filter);
        renderMarkers();
        if (state.reveal) {
            state.reveal = false;
            root.querySelector(".pm-dispatch-item.is-open")?.scrollIntoView({ block: "nearest", behavior: "smooth" });
        }
    }

    async function loadLive() {
        state.loading?.abort();
        const controller = new AbortController();
        state.loading = controller;
        const url = `/dispatch?handler=Live${state.selectedId ? `&vehicle=${encodeURIComponent(state.selectedId)}` : ""}`;
        try {
            const response = await fetch(url, { credentials: "same-origin", signal: controller.signal, headers: { Accept: "text/html" } });
            if (response.status === 401) {
                window.location.href = "/login?returnUrl=%2Fdispatch";
                return;
            }
            if (!response.ok) throw new Error(`Osvežavanje nije uspelo (${response.status}).`);
            applySlots(await response.text());
        } catch (error) {
            if (error.name !== "AbortError") window.ProMapCargo?.toast?.show({ title: "Dispečing", text: error.message }, "warning");
        } finally {
            if (state.loading === controller) state.loading = null;
        }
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
            wheelPxPerZoomLevel: 90
        }).setView([44.9, 20.5], 7);
        L.control.scale({ imperial: false, position: "bottomleft" }).addTo(state.map);
        void window.ProMap?.MapLayers?.attachToLeaflet(state.map, { archiveUrl: element.dataset.mapArchive || "/maps/europe.pmtiles" }).catch(console.error);
        setTimeout(() => state.map.invalidateSize(), 150);
        if (window.ResizeObserver) new ResizeObserver(() => state.map.invalidateSize()).observe(element);
    }

    function icon(vehicle, selected) {
        const color = COLORS[vehicle.motion] || COLORS.offline;
        const size = selected ? 34 : 26;
        const shape = vehicle.motion === "moving" && vehicle.bearing != null
            ? `<svg viewBox="0 0 24 24" width="${size}" height="${size}" style="transform:rotate(${Math.round(vehicle.bearing)}deg)"><path d="M12 2 20 21 12 16 4 21Z" fill="${color}" stroke="#04201b" stroke-width="1.5"/></svg>`
            : `<svg viewBox="0 0 24 24" width="${size}" height="${size}"><circle cx="12" cy="12" r="8" fill="${color}" stroke="${selected ? "#ecfdf5" : "#04201b"}" stroke-width="2"/></svg>`;
        return L.divIcon({ className: `pm-telematics-marker${selected ? " is-selected" : ""}`, html: shape, iconSize: [size, size], iconAnchor: [size / 2, size / 2] });
    }

    function renderMarkers() {
        if (!state.map) return;
        const seen = new Set();
        state.positions.forEach(vehicle => {
            seen.add(vehicle.id);
            const selected = vehicle.id === state.selectedId;
            let marker = state.markers.get(vehicle.id);
            if (!marker) {
                marker = L.marker([vehicle.latitude, vehicle.longitude], { keyboard: true, title: vehicle.registration }).addTo(state.map);
                marker.on("click", () => select(vehicle.id));
                state.markers.set(vehicle.id, marker);
            }
            marker.setLatLng([vehicle.latitude, vehicle.longitude]);
            marker.setIcon(icon(vehicle, selected));
            marker.setZIndexOffset(selected ? 1000 : 0);
            marker.unbindTooltip();
            marker.bindTooltip(`${escapeHtml(vehicle.registration)}${vehicle.driver ? ` · ${escapeHtml(vehicle.driver)}` : ""}`, { direction: "top", offset: [0, -14] });
        });
        for (const [id, marker] of state.markers) {
            if (!seen.has(id)) {
                marker.remove();
                state.markers.delete(id);
            }
        }
        const count = $("mapFleetCount");
        if (count) count.textContent = String(state.markers.size);
        if (!state.fitted && state.markers.size > 0) {
            state.fitted = true;
            if (state.selectedId) focusSelected(); else fitMap();
        }
    }

    function fitMap() {
        if (!state.map || state.markers.size === 0) return;
        state.map.fitBounds(L.latLngBounds([...state.markers.values()].map(m => m.getLatLng())), { padding: [40, 40], maxZoom: 13 });
    }

    function focusSelected() {
        const marker = state.selectedId && state.markers.get(state.selectedId);
        if (marker && state.map) state.map.setView(marker.getLatLng(), Math.max(state.map.getZoom(), 14), { animate: true });
    }

    async function toggleTrack() {
        if (!state.map || !state.selectedId) return;
        if (state.track && state.trackFor === state.selectedId) {
            state.track.remove();
            state.track = null;
            state.trackFor = null;
            return;
        }
        const vehicleId = state.selectedId;
        try {
            const response = await fetch(`/api/dispatch/vehicles/${encodeURIComponent(vehicleId)}/track?hours=${TRACK_HOURS}`, { headers: { Accept: "application/json" }, credentials: "same-origin" });
            if (!response.ok || vehicleId !== state.selectedId) return;
            const points = (await response.json()).map(p => [p.lat, p.lon]);
            state.track?.remove();
            state.track = points.length > 1 ? L.polyline(points, { color: "#38bdf8", weight: 4, opacity: 0.85, lineJoin: "round" }).addTo(state.map) : null;
            state.trackFor = state.track ? vehicleId : null;
            if (state.track) state.map.fitBounds(state.track.getBounds(), { padding: [40, 40], maxZoom: 15 });
            else window.ProMapCargo?.toast?.show({ title: "Trag", text: `Nema pozicija u poslednjih ${TRACK_HOURS} h.` }, "info");
        } catch (error) {
            console.warn("Trag nije učitan:", error);
        }
    }

    // ---- Choice, filter ----

    function select(id) {
        state.selectedId = id || null;
        root.dataset.selected = state.selectedId || "";
        const url = new URL(window.location.href);
        if (state.selectedId) url.searchParams.set("vehicle", state.selectedId); else url.searchParams.delete("vehicle");
        history.replaceState(null, "", url);
        if (state.trackFor !== state.selectedId) {
            state.track?.remove();
            state.track = null;
            state.trackFor = null;
        }
        root.querySelectorAll("[data-vehicle].pm-dispatch-vehicle").forEach(item => item.classList.toggle("is-selected", item.dataset.vehicle === state.selectedId));
        // A vehicle chosen on the map must be seen in the list: show the panel and scroll to it.
        if (state.selectedId) {
            setPanelHidden(false);
            state.reveal = true;
        }
        renderMarkers();
        if (state.selectedId) focusSelected(); else fitMap();
        loadLive();
    }

    function applyFilter() {
        const text = ($("dispatchSearch")?.value || "").trim().toLowerCase();
        let shown = 0;
        root.querySelectorAll(".pm-dispatch-item").forEach(item => {
            const visible = (state.filter === "all" || item.dataset.motion === state.filter) && (!text || (item.dataset.search || "").includes(text));
            item.hidden = !visible;
            if (visible) shown++;
        });
        const list = root.querySelector('[data-slot="list"]');
        let empty = list?.querySelector(".pm-dispatch-filter-empty");
        if (list && shown === 0 && list.querySelector(".pm-dispatch-item")) {
            if (!empty) {
                empty = document.createElement("div");
                empty.className = "pm-dispatch-empty pm-dispatch-filter-empty";
                empty.textContent = "Nijedno vozilo ne odgovara filteru.";
                list.appendChild(empty);
            }
        } else {
            empty?.remove();
        }
    }

    function setFilter(filter) {
        state.filter = filter;
        root.querySelectorAll(".pm-dispatch-chip").forEach(chip => chip.classList.toggle("is-active", chip.dataset.filter === filter));
        applyFilter();
    }

    // ---- Panel: hidden, the map takes the whole page ----

    function setPanelHidden(hidden) {
        root.classList.toggle("is-panel-hidden", hidden);
        $("dispatchPanelToggle")?.setAttribute("aria-expanded", hidden ? "false" : "true");
        try {
            localStorage.setItem(PANEL_KEY, hidden ? "1" : "0");
        } catch { /* private mode: the choice just is not remembered */ }
    }

    // ---- Live positions from the phones (SignalR, company fleet group) ----

    function applyLivePosition(position) {
        const id = position?.vehicleId;
        const vehicle = id && state.positions.find(v => v.id === id);
        if (!vehicle || position.latitude == null || position.longitude == null) return;
        vehicle.latitude = position.latitude;
        vehicle.longitude = position.longitude;
        vehicle.bearing = position.bearing ?? vehicle.bearing;
        vehicle.speedKmh = position.speedKmh ?? vehicle.speedKmh;
        vehicle.motion = (position.speedKmh ?? 0) > 3 ? "moving" : "stopped";
        renderMarkers();
    }

    async function startLive() {
        if (!window.signalR) return;
        const connection = new signalR.HubConnectionBuilder()
            .withUrl("/hubs/navigation-telemetry")
            .withAutomaticReconnect()
            .configureLogging(signalR.LogLevel.Warning)
            .build();
        connection.on("vehiclePositionUpdated", applyLivePosition);
        connection.onreconnected(() => connection.invoke("JoinCompany").catch(() => { }));
        try {
            await connection.start();
            await connection.invoke("JoinCompany");
        } catch (error) {
            console.warn("Uživo pozicije nisu dostupne:", error);
        }
    }

    // ---- Events ----

    function bindEvents() {
        root.addEventListener("click", event => {
            const vehicle = event.target.closest("[data-vehicle]");
            if (vehicle && !event.target.closest("a[href]:not([data-vehicle])")) {
                event.preventDefault();
                const isRow = vehicle.classList.contains("pm-dispatch-vehicle");
                select(isRow && vehicle.dataset.vehicle === state.selectedId ? null : vehicle.dataset.vehicle);
                return;
            }
            if (event.target.closest("[data-track]")) toggleTrack();
            const chip = event.target.closest(".pm-dispatch-chip");
            if (chip) setFilter(chip.dataset.filter);
        });
        $("dispatchPanelToggle")?.addEventListener("click", () => setPanelHidden(!root.classList.contains("is-panel-hidden")));
        $("dispatchSearch")?.addEventListener("input", applyFilter);
        $("dispatchFitMap")?.addEventListener("click", fitMap);
        $("dispatchRefresh")?.addEventListener("click", loadLive);
        document.addEventListener("keydown", event => {
            if (event.key === "Escape" && state.selectedId) select(null);
        });
        document.addEventListener("visibilitychange", () => {
            if (!document.hidden) loadLive();
        });
    }

    function initialize() {
        state.positions = readPositions(root);
        let hidden = false;
        try {
            hidden = localStorage.getItem(PANEL_KEY) === "1";
        } catch { /* ignore */ }
        setPanelHidden(hidden && !state.selectedId);
        setFilter(state.filter);
        initMap();
        bindEvents();
        renderMarkers();
        startLive();
        window.setInterval(() => {
            if (!document.hidden) loadLive();
        }, REFRESH_MS);
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initialize, { once: true });
    } else {
        initialize();
    }
})();
