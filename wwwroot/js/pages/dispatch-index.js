(() => {
    "use strict";

    // Dispečing. The map is the page; one panel on the right holds the vehicle list, where the
    // chosen vehicle opens downwards with its details. The server renders the panel
    // (Pages/Dispatch/_Dispatch*.cshtml); this script only:
    // - draws the map from the positions the server put into the page,
    // - asks the server for the same HTML again (?handler=Live) every 15 s and on a choice,
    // - moves a vehicle at once when a phone sends a position (SignalR); every new position is
    //   reached by a glide, and the chosen vehicle is followed by the map,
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
        trackCasing: null,
        heading: new Map(),
        trackFor: null,
        selectedId: root.dataset.selected || null,
        fitted: false,
        loading: null,
        kept: new Map(),
        reveal: false,
        replay: null,
        motion: new Map(),
        animating: false,
        follow: false,
        trackLive: false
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
        // New rows and chips: the search and the chosen state are applied again (js/core/live-search.js).
        window.jQuery?.(root).trigger("live:refresh");
        renderMarkers();
        if (state.reveal) {
            state.reveal = false;
            root.querySelector(".pm-dispatch-item.is-open")?.scrollIntoView({ block: "nearest" });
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
        // The dispatcher moved the map himself: stop following the chosen vehicle.
        state.map.on("dragstart", () => { state.follow = false; });
        void window.ProMap?.MapLayers?.attachToLeaflet(state.map, { archiveUrl: element.dataset.mapArchive || "/maps/europe.pmtiles" }).catch(console.error);
        setTimeout(() => state.map.invalidateSize(), 150);
        state.map.on("zoomend", thinTags);
        if (window.ResizeObserver) new ResizeObserver(() => state.map.invalidateSize()).observe(element);
    }

    // Plates must not cover each other: the chosen vehicle's comes first, then those that drive;
    // a plate that would lie on an earlier one stays hidden until the map is closer.
    const TAG_ORDER = { moving: 1, stopped: 2, offline: 3 };
    const TAG_WIDTH = 112;
    const TAG_HEIGHT = 26;

    function thinTags() {
        if (!state.map) return;
        const rank = vehicle => vehicle.id === state.selectedId ? 0 : TAG_ORDER[vehicle.motion] ?? 3;
        const placed = [];
        [...state.positions].sort((a, b) => rank(a) - rank(b)).forEach(vehicle => {
            const marker = state.markers.get(vehicle.id);
            if (!marker) return;
            const point = state.map.latLngToContainerPoint(marker.getLatLng());
            const free = placed.every(other => Math.abs(other.x - point.x) >= TAG_WIDTH || Math.abs(other.y - point.y) >= TAG_HEIGHT);
            if (free) placed.push(point);
            marker.getElement()?.classList.toggle("is-tag-hidden", !free);
        });
    }

    // iTrack sends no direction: it is taken from the last move of at least 30 m.
    function bearingBetween(from, to) {
        const rad = Math.PI / 180;
        const dLon = (to.lng - from.lng) * rad;
        const y = Math.sin(dLon) * Math.cos(to.lat * rad);
        const x = Math.cos(from.lat * rad) * Math.sin(to.lat * rad) - Math.sin(from.lat * rad) * Math.cos(to.lat * rad) * Math.cos(dLon);
        return (Math.atan2(y, x) / rad + 360) % 360;
    }

    function icon(vehicle, selected) {
        const bearing = vehicle.bearing ?? state.heading.get(vehicle.id);
        const color = COLORS[vehicle.motion] || COLORS.offline;
        const size = selected ? 34 : 26;
        const shape = vehicle.motion === "moving" && bearing != null
            ? `<svg viewBox="0 0 24 24" width="${size}" height="${size}" style="transform:rotate(${Math.round(bearing)}deg)"><path d="M12 2 20 21 12 16 4 21Z" fill="${color}" stroke="${selected ? "#ecfdf5" : "#04201b"}" stroke-width="1.5" stroke-linejoin="round"/></svg>`
            : `<svg viewBox="0 0 24 24" width="${size}" height="${size}"><circle cx="12" cy="12" r="8" fill="${color}" stroke="${selected ? "#ecfdf5" : "#04201b"}" stroke-width="2"/></svg>`;
        const speed = vehicle.motion === "moving" && vehicle.speedKmh != null ? ` <small>${Math.round(vehicle.speedKmh)}</small>` : "";
        const tag = `<span class="pm-dispatch-tag" data-motion="${escapeHtml(vehicle.motion)}">${escapeHtml(vehicle.registration)}${speed}</span>`;
        return L.divIcon({ className: `pm-telematics-marker${selected ? " is-selected" : ""}`, html: shape + tag, iconSize: [size, size], iconAnchor: [size / 2, size / 2] });
    }

    // ---- Live motion: a vehicle glides from where it is shown to its new position ----
    // Positions come every 15-30 s (iTrack, the page refresh, a phone). Like the phone's
    // navigation, each new fix starts a glide a little longer than the gap between fixes, so the
    // truck moves on without stopping; it is shown up to one gap behind its real position.
    // A chosen vehicle is followed by the map until the dispatcher moves the map himself, and
    // its shown 12-h path grows with it.

    const reduceMotion = window.matchMedia?.("(prefers-reduced-motion: reduce)");

    function glideTo(id, marker, latitude, longitude) {
        const now = performance.now();
        const anim = state.motion.get(id);
        const current = marker.getLatLng();
        const target = L.latLng(latitude, longitude);
        if (anim && anim.to.equals(target)) return;
        const jump = current.distanceTo(target);
        const moved = (anim?.to ?? current).distanceTo(target);
        if (moved >= 30) state.heading.set(id, bearingBetween(anim?.to ?? current, target));
        let interval = anim?.interval ?? REFRESH_MS;
        if (anim?.receivedAt) interval = interval * 0.7 + Math.min(Math.max(now - anim.receivedAt, 2000), 30000) * 0.3;
        // A long jump (signal back after a gap, first fix) or no motion wanted: shown at once.
        const duration = jump < 1 || jump > 3000 || reduceMotion?.matches ? 0 : interval * 1.1;
        if (id === state.selectedId && state.track && state.trackFor === id) {
            // The path keeps a fixed point where this glide starts; its last point moves with the truck.
            const points = state.track.getLatLngs();
            if (state.trackLive) points[points.length - 1] = current; else points.push(current);
            points.push(current);
            state.trackLive = true;
            drawTrack(points);
        }
        state.motion.set(id, { from: current, to: target, start: now, duration, interval, receivedAt: now });
        if (!state.animating) {
            state.animating = true;
            requestAnimationFrame(animate);
        }
    }

    function animate(now) {
        let running = false;
        for (const [id, anim] of state.motion) {
            const marker = state.markers.get(id);
            if (!marker || anim.done) continue;
            const t = anim.duration === 0 ? 1 : Math.min(1, (now - anim.start) / anim.duration);
            const position = L.latLng(
                anim.from.lat + (anim.to.lat - anim.from.lat) * t,
                anim.from.lng + (anim.to.lng - anim.from.lng) * t);
            marker.setLatLng(position);
            if (id === state.selectedId) {
                if (state.follow) state.map.panTo(position, { animate: false });
                if (state.trackLive && state.trackFor === id && state.track) {
                    const points = state.track.getLatLngs();
                    points[points.length - 1] = position;
                    drawTrack(points);
                }
            }
            if (t < 1) running = true; else anim.done = true;
        }
        state.animating = running;
        if (running) requestAnimationFrame(animate);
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
            glideTo(vehicle.id, marker, vehicle.latitude, vehicle.longitude);
            marker.setIcon(icon(vehicle, selected));
            marker.setZIndexOffset(selected ? 1000 : 0);
            marker.unbindTooltip();
            marker.bindTooltip(`${escapeHtml(vehicle.registration)}${vehicle.driver ? ` · ${escapeHtml(vehicle.driver)}` : ""}`, { direction: "top", offset: [0, -14] });
        });
        for (const [id, marker] of state.markers) {
            if (!seen.has(id)) {
                marker.remove();
                state.markers.delete(id);
                state.motion.delete(id);
                state.heading.delete(id);
            }
        }
        const count = $("mapFleetCount");
        if (count) count.textContent = String(state.markers.size);
        if (!state.fitted && state.markers.size > 0) {
            state.fitted = true;
            if (state.selectedId) focusSelected(); else fitMap();
        }
        thinTags();
    }

    function fitMap() {
        if (!state.map || state.markers.size === 0) return;
        state.follow = false;
        state.map.fitBounds(L.latLngBounds([...state.markers.values()].map(m => m.getLatLng())), { paddingTopLeft: [70, 70], paddingBottomRight: [70, 50], maxZoom: 13 });
    }

    function focusSelected() {
        const marker = state.selectedId && state.markers.get(state.selectedId);
        if (!marker || !state.map) return;
        state.follow = true;
        state.map.setView(marker.getLatLng(), Math.max(state.map.getZoom(), 14), { animate: true });
    }

    function drawTrack(points) {
        state.track.setLatLngs(points);
        state.trackCasing?.setLatLngs(points);
    }

    function dropTrack() {
        state.track?.remove();
        state.trackCasing?.remove();
        state.track = state.trackCasing = null;
        state.trackFor = null;
        state.trackLive = false;
        closeReplay();
    }

    async function toggleTrack() {
        if (!state.map || !state.selectedId) return;
        if (state.track && state.trackFor === state.selectedId) {
            dropTrack();
            return;
        }
        const vehicleId = state.selectedId;
        try {
            const response = await fetch(`/api/dispatch/vehicles/${encodeURIComponent(vehicleId)}/track?hours=${TRACK_HOURS}`, { headers: { Accept: "application/json" }, credentials: "same-origin" });
            if (!response.ok || vehicleId !== state.selectedId) return;
            const fixes = await response.json();
            const points = fixes.map(p => [p.lat, p.lon]);
            dropTrack();
            // A dark edge under the path keeps it apart from the roads it lies on.
            if (points.length > 1) state.trackCasing = L.polyline(points, { color: "#04131c", weight: 8, opacity: 0.8, lineJoin: "round", interactive: false }).addTo(state.map);
            state.track = points.length > 1 ? L.polyline(points, { color: "#38bdf8", weight: 4, opacity: 0.85, lineJoin: "round" }).addTo(state.map) : null;
            state.trackFor = state.track ? vehicleId : null;
            state.trackLive = false;
            if (state.track) state.follow = false;
            if (state.track) {
                state.map.fitBounds(state.track.getBounds(), { padding: [40, 40], maxZoom: 15 });
                openReplay(fixes);
            }
            else window.ProMapCargo?.toast?.show({ title: "Trag", text: `Nema pozicija u poslednjih ${TRACK_HOURS} h.` }, "info");
        } catch (error) {
            console.warn("Trag nije učitan:", error);
        }
    }

    // ---- Replay of the shown path: a marker drives it again, with time, speed and stops ----
    // The path's fixes carry time and speed (api/dispatch/vehicles/{id}/track). A stop is a
    // stretch under 3 km/h of at least 5 minutes; it is marked on the path with its duration.

    const STOP_KMH = 3;
    const STOP_MIN_MS = 5 * 60000;
    const timeFormat = new Intl.DateTimeFormat("sr-Latn-RS", { hour: "2-digit", minute: "2-digit" });

    function findStops(fixes) {
        const stops = [];
        let start = null;
        fixes.forEach((fix, index) => {
            const still = (fix.speedKmh ?? 0) < STOP_KMH;
            if (still && start === null) start = index;
            if ((!still || index === fixes.length - 1) && start !== null) {
                const end = still ? index : index - 1;
                if (fixes[end].t - fixes[start].t >= STOP_MIN_MS) stops.push({ from: fixes[start], to: fixes[end] });
                start = null;
            }
        });
        return stops;
    }

    function openReplay(raw) {
        const bar = $("dispatchReplay");
        const fixes = raw.map(p => ({ lat: p.lat, lon: p.lon, speedKmh: p.speedKmh, t: Date.parse(p.timestamp) }))
            .filter(p => Number.isFinite(p.t));
        if (!bar || fixes.length < 2) return;
        const layer = L.layerGroup().addTo(state.map);
        findStops(fixes).forEach(stop => {
            const minutes = Math.round((stop.to.t - stop.from.t) / 60000);
            L.circleMarker([stop.from.lat, stop.from.lon], { radius: 7, color: "#04201b", weight: 2, fillColor: COLORS.stopped, fillOpacity: 0.95 })
                .bindTooltip(`Stajanje ${timeFormat.format(stop.from.t)}–${timeFormat.format(stop.to.t)} (${minutes} min)`, { direction: "top" })
                .addTo(layer);
        });
        const cursor = L.circleMarker([fixes[0].lat, fixes[0].lon], { radius: 8, color: "#ecfdf5", weight: 3, fillColor: "#38bdf8", fillOpacity: 1 }).addTo(layer);
        state.replay = { fixes, layer, cursor, at: fixes[0].t, playing: false, last: 0 };
        bar.hidden = false;
        replayShow(fixes[fixes.length - 1].t);
    }

    function closeReplay() {
        if (!state.replay) return;
        state.replay.layer.remove();
        state.replay = null;
        const bar = $("dispatchReplay");
        if (bar) bar.hidden = true;
        setReplayPlaying(false);
    }

    // The point of the path at a moment: between the two fixes around it.
    function replayShow(time) {
        const replay = state.replay;
        if (!replay) return;
        const { fixes } = replay;
        replay.at = Math.min(Math.max(time, fixes[0].t), fixes[fixes.length - 1].t);
        let i = fixes.findIndex(f => f.t >= replay.at);
        if (i <= 0) i = 1;
        const a = fixes[i - 1];
        const b = fixes[i];
        const k = b.t === a.t ? 1 : (replay.at - a.t) / (b.t - a.t);
        replay.cursor.setLatLng([a.lat + (b.lat - a.lat) * k, a.lon + (b.lon - a.lon) * k]);
        const span = fixes[fixes.length - 1].t - fixes[0].t;
        const slider = $("replaySlider");
        if (slider) slider.value = String(Math.round(((replay.at - fixes[0].t) / span) * 1000));
        const label = $("replayTime");
        const speed = b.speedKmh ?? a.speedKmh;
        if (label) label.textContent = `${timeFormat.format(replay.at)} · ${speed == null ? "—" : `${Math.round(speed)} km/h`}`;
    }

    function setReplayPlaying(playing) {
        const button = $("replayPlay");
        if (state.replay) state.replay.playing = playing;
        if (button) {
            button.setAttribute("aria-pressed", playing ? "true" : "false");
            button.setAttribute("aria-label", playing ? "Pauza" : "Pusti vožnju");
            button.classList.toggle("is-playing", playing);
        }
        if (playing && state.replay) {
            const replay = state.replay;
            if (replay.at >= replay.fixes[replay.fixes.length - 1].t) replay.at = replay.fixes[0].t;
            replay.last = performance.now();
            requestAnimationFrame(replayFrame);
        }
    }

    function replayFrame(now) {
        const replay = state.replay;
        if (!replay?.playing) return;
        const factor = Number($("replaySpeed")?.value || 300);
        replayShow(replay.at + (now - replay.last) * factor);
        replay.last = now;
        if (replay.at >= replay.fixes[replay.fixes.length - 1].t) {
            setReplayPlaying(false);
            return;
        }
        requestAnimationFrame(replayFrame);
    }

    function bindReplay() {
        $("replayPlay")?.addEventListener("click", () => setReplayPlaying(!state.replay?.playing));
        $("replayClose")?.addEventListener("click", dropTrack);
        $("replaySlider")?.addEventListener("input", event => {
            const replay = state.replay;
            if (!replay) return;
            const { fixes } = replay;
            replayShow(fixes[0].t + (Number(event.target.value) / 1000) * (fixes[fixes.length - 1].t - fixes[0].t));
        });
    }

    // ---- Choice, filter ----

    function select(id) {
        state.selectedId = id || null;
        root.dataset.selected = state.selectedId || "";
        const url = new URL(window.location.href);
        if (state.selectedId) url.searchParams.set("vehicle", state.selectedId); else url.searchParams.delete("vehicle");
        history.replaceState(null, "", url);
        if (state.trackFor !== state.selectedId) dropTrack();
        state.follow = !!state.selectedId;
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
        // Rejoin the fleet group after every successful connection. Automatic reconnect
        // does not retry a failed initial start, so retry that path explicitly as well.
        let retryDelay = 2000;
        let retryTimer = null;
        let joinRetryDelay = 2000;
        let joinRetryTimer = null;
        const joinFleet = async () => {
            try {
                await connection.invoke("JoinCompany");
                joinRetryDelay = 2000;
            } catch (error) {
                console.warn("Pridruživanje fleet grupi nije uspelo:", error);
                // The socket may be connected while the group invocation failed. Retry the
                // invocation itself; restarting an already-connected HubConnection won't work.
                if (joinRetryTimer === null) {
                    joinRetryTimer = window.setTimeout(async () => {
                        joinRetryTimer = null;
                        if (connection.state === signalR.HubConnectionState.Connected) {
                            await joinFleet();
                        }
                    }, joinRetryDelay);
                    joinRetryDelay = Math.min(joinRetryDelay * 2, 30000);
                }
            }
        };
        const scheduleStart = () => {
            if (retryTimer !== null) return;
            retryTimer = window.setTimeout(async () => {
                retryTimer = null;
                if (connection.state !== signalR.HubConnectionState.Disconnected) return;
                try {
                    await connection.start();
                    retryDelay = 2000;
                    await joinFleet();
                } catch (error) {
                    console.warn("Realtime veza nije dostupna; pokušavam ponovo:", error);
                    retryDelay = Math.min(retryDelay * 2, 30000);
                    scheduleStart();
                }
            }, retryDelay);
        };
        connection.onreconnected(async () => {
            retryDelay = 2000;
            await joinFleet();
        });
        connection.onclose(() => scheduleStart());
        try {
            await connection.start();
            await joinFleet();
        } catch (error) {
            console.warn("Uživo pozicije nisu dostupne; pokušavam ponovo:", error);
            scheduleStart();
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
            // State chips and search: js/core/live-search.js.
        });
        $("dispatchPanelToggle")?.addEventListener("click", () => setPanelHidden(!root.classList.contains("is-panel-hidden")));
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
        initMap();
        bindEvents();
        bindReplay();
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
