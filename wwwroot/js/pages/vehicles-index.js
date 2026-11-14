(() => {
    "use strict";

    // Vozila. The server renders the counters, the table and the chosen vehicle's panel
    // (Pages/Vehicles/Index.cshtml, _VehiclePanel.cshtml). This script only filters the table,
    // loads another vehicle's panel (?handler=Panel) and saves the driver/trailer assignment;
    // a double click opens the vehicle card.

    const root = document.querySelector('[data-module="vehicles"]');
    if (!root) return;

    const $ = id => document.getElementById(id);
    const rows = () => [...root.querySelectorAll("tr[data-vehicle-id]")];
    const toast = window.ProMapCargo?.toast;
    let selected = root.dataset.selected || "";
    let loading = null;

    function applyFilter() {
        const text = ($("vehicleSearch")?.value || "").trim().toLowerCase();
        const status = $("vehicleStatusFilter")?.value || "";
        const gps = $("vehicleGpsFilter")?.value || "";
        let shown = 0;
        rows().forEach(row => {
            const visible = (!status || row.dataset.status === status) && (!gps || row.dataset.gps === gps) && (!text || (row.dataset.search || "").includes(text));
            row.hidden = !visible;
            if (visible) shown++;
        });
        const results = $("vehicleResults");
        if (results) results.textContent = `${shown} od ${rows().length} vozila`;
    }

    function remember(id) {
        selected = id;
        const url = new URL(window.location.href);
        url.searchParams.set("vehicle", id);
        history.replaceState(null, "", url);
        $("refreshVehicles")?.setAttribute("href", `/vehicles?vehicle=${encodeURIComponent(id)}`);
    }

    async function choose(id) {
        if (!id) return;
        rows().forEach(row => row.classList.toggle("selected", row.dataset.vehicleId === id));
        remember(id);

        loading?.abort();
        const controller = new AbortController();
        loading = controller;
        const panel = $("vehicleDetails");
        panel?.setAttribute("aria-busy", "true");
        try {
            const response = await fetch(`/vehicles?handler=Panel&id=${encodeURIComponent(id)}`, { credentials: "same-origin", signal: controller.signal });
            if (!response.ok) throw new Error(`Detalji vozila nisu učitani (${response.status}).`);
            if (panel) panel.innerHTML = await response.text();
            window.lucide?.createIcons?.();
        } catch (error) {
            if (error.name !== "AbortError") toast?.show({ title: "Vozila", text: error.message }, "warning");
        } finally {
            panel?.removeAttribute("aria-busy");
        }
    }

    // Dodela: the only place where a driver and a trailer are put on a vehicle. The whole page is
    // read again afterwards, since the driver, the trailer and their previous vehicles all change.
    async function saveAssignment(form) {
        const button = form.querySelector('button[type="submit"]');
        const status = form.querySelector("[data-assignment-status]");
        if (!button || button.disabled) return;

        button.disabled = true;
        if (status) status.textContent = "Čuvanje…";
        try {
            await window.ProMapCargo.http.put(`/api/business/vehicles/${encodeURIComponent(form.dataset.vehicleId)}/assignment`, {
                driverId: form.elements.driverId.value || null,
                trailerId: form.elements.trailerId.value || null,
            });
            window.location.href = `/vehicles?vehicle=${encodeURIComponent(form.dataset.vehicleId)}`;
        } catch (error) {
            const message = error?.message || "Dodelu nije moguće sačuvati.";
            if (status) status.textContent = message;
            toast?.error?.(message);
            button.disabled = false;
        }
    }

    root.addEventListener("click", event => {
        const row = event.target.closest("tr[data-vehicle-id]");
        if (row && !event.target.closest("a")) choose(row.dataset.vehicleId);
    });
    root.addEventListener("dblclick", event => {
        const row = event.target.closest("tr[data-vehicle-id]");
        if (row) window.location.href = `/vehicles/details/${encodeURIComponent(row.dataset.vehicleId)}`;
    });
    root.addEventListener("keydown", event => {
        const row = event.target.closest("tr[data-vehicle-id]");
        if (row && event.target === row && (event.key === "Enter" || event.key === " ")) {
            event.preventDefault();
            choose(row.dataset.vehicleId);
        }
    });
    root.addEventListener("submit", event => {
        const form = event.target.closest("#vehicleAssignmentForm");
        if (!form) return;
        event.preventDefault();
        saveAssignment(form);
    });
    $("vehicleSearch")?.addEventListener("input", applyFilter);
    $("vehicleStatusFilter")?.addEventListener("change", applyFilter);
    $("vehicleGpsFilter")?.addEventListener("change", applyFilter);

    if (selected) $("refreshVehicles")?.setAttribute("href", `/vehicles?vehicle=${encodeURIComponent(selected)}`);
})();
