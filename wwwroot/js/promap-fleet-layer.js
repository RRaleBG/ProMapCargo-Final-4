/*
 * Company vehicles on the navigation map, for dispatch in the app ("Flota uživo").
 *
 * The app reads /api/dispatch/vehicles with its own sign-in and hands the list to
 * window.ProMapFleet.set(vehicles); the page itself needs no sign-in. One marker per
 * vehicle with a position (green moving, amber standing, grey no signal for 30 min),
 * the registration next to it, a tap shows driver, speed, time and address.
 * Nothing happens until set() is called, so the web navigation is not affected.
 */
(function () {
    "use strict";

    const COLORS = { moving: "#10b981", stopped: "#f59e0b", offline: "#64748b" };
    const state = { map: null, markers: new Map(), fitted: false, pending: null };

    function escapeText(value) {
        const span = document.createElement("span");
        span.textContent = value ?? "";
        return span.innerHTML;
    }

    function timeText(value) {
        if (!value) return "nema pozicije";
        const date = new Date(value);
        return Number.isNaN(date.getTime())
            ? "—"
            : date.toLocaleString("sr-Latn-RS", { day: "2-digit", month: "2-digit", hour: "2-digit", minute: "2-digit" });
    }

    function markerElement(vehicle) {
        const element = document.createElement("div");
        element.style.cssText = "display:flex;align-items:center;gap:4px;cursor:pointer;transform:translateY(-2px)";
        const dot = document.createElement("div");
        dot.className = "promap-fleet-dot";
        dot.style.cssText = "width:16px;height:16px;border-radius:50%;border:2px solid #0b1512;box-shadow:0 0 0 2px rgba(255,255,255,.65)";
        const label = document.createElement("div");
        label.className = "promap-fleet-label";
        label.style.cssText = "background:rgba(11,21,18,.88);color:#e2e8f0;font:600 11px/1.2 system-ui,sans-serif;padding:2px 6px;border-radius:6px;white-space:nowrap";
        element.append(dot, label);
        return element;
    }

    function updateMarker(marker, vehicle) {
        const element = marker.getElement();
        element.querySelector(".promap-fleet-dot").style.background = COLORS[vehicle.motion] ?? COLORS.offline;
        element.querySelector(".promap-fleet-label").textContent = vehicle.registration || vehicle.name || "Vozilo";
        const speed = Number.isFinite(Number(vehicle.speedKmh)) && vehicle.speedKmh !== null ? `${Math.round(vehicle.speedKmh)} km/h` : "—";
        const motion = vehicle.motion === "moving" ? "u vožnji" : vehicle.motion === "stopped" ? "stoji" : "bez signala";
        marker.getPopup()?.setHTML(
            `<strong>${escapeText(vehicle.registration)}</strong> ${escapeText(vehicle.name ?? "")}` +
            `<div>Vozač: ${escapeText(vehicle.driver ?? "—")}</div>` +
            `<div>${motion} · ${speed}</div>` +
            `<div>${escapeText(timeText(vehicle.fixAt))}</div>` +
            (vehicle.address ? `<div style="opacity:.8">${escapeText(vehicle.address)}</div>` : ""),
        );
    }

    function apply(vehicles) {
        const map = state.map;
        if (!map || !window.maplibregl) {
            state.pending = vehicles;
            return false;
        }

        const seen = new Set();
        const bounds = new window.maplibregl.LngLatBounds();
        for (const vehicle of vehicles ?? []) {
            const lat = Number(vehicle.latitude);
            const lon = Number(vehicle.longitude);
            if (!vehicle.id || !Number.isFinite(lat) || !Number.isFinite(lon) || vehicle.latitude === null) continue;
            seen.add(vehicle.id);
            bounds.extend([lon, lat]);

            let marker = state.markers.get(vehicle.id);
            if (!marker) {
                marker = new window.maplibregl.Marker({ element: markerElement(vehicle), anchor: "left" })
                    .setLngLat([lon, lat])
                    .setPopup(new window.maplibregl.Popup({ offset: 14, closeButton: true }))
                    .addTo(map);
                state.markers.set(vehicle.id, marker);
            } else {
                marker.setLngLat([lon, lat]);
            }
            updateMarker(marker, vehicle);
        }

        for (const [id, marker] of state.markers) {
            if (!seen.has(id)) {
                marker.remove();
                state.markers.delete(id);
            }
        }

        // The whole fleet once; afterwards the dispatcher's own pan and zoom stay.
        if (!state.fitted && !bounds.isEmpty()) {
            state.fitted = true;
            map.fitBounds(bounds, { padding: 60, maxZoom: 12, duration: 0 });
        }
        return true;
    }

    /** Count of vehicles with a position, or -1 when the map is not ready yet. */
    function set(vehicles) {
        return apply(Array.isArray(vehicles) ? vehicles : []) ? state.markers.size : -1;
    }

    /** Zooms to one vehicle and opens its details. */
    function focus(id) {
        const marker = state.markers.get(id);
        if (!marker || !state.map) return false;
        state.map.easeTo({ center: marker.getLngLat(), zoom: Math.max(state.map.getZoom(), 13) });
        if (!marker.getPopup().isOpen()) marker.togglePopup();
        return true;
    }

    window.addEventListener("promap:navigation-map-ready", (event) => {
        state.map = event.detail?.map ?? null;
        if (state.pending) apply(state.pending);
    });

    window.ProMapFleet = { set, focus, ready: () => Boolean(state.map) };
})();
