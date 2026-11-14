(() => {
    "use strict";

    // Vozači. The server renders the counters, the table and the chosen driver's panel
    // (Pages/Drivers/Index.cshtml, _DriverPanel.cshtml). This script only filters the table and
    // loads another driver's panel (?handler=Panel); a double click opens the driver card.

    const root = document.querySelector('[data-module="drivers"]');
    if (!root) return;

    const $ = id => document.getElementById(id);
    const rows = () => [...root.querySelectorAll("tr[data-driver-id]")];
    let loading = null;

    function applyFilter() {
        const text = ($("driverSearch")?.value || "").trim().toLowerCase();
        const status = $("driverStatusFilter")?.value || "";
        const gps = $("driverGpsFilter")?.value || "";
        let shown = 0;
        rows().forEach(row => {
            const visible = (!status || row.dataset.status === status) && (!gps || row.dataset.gps === gps) && (!text || (row.dataset.search || "").includes(text));
            row.hidden = !visible;
            if (visible) shown++;
        });
        const results = $("driverResults");
        if (results) results.textContent = `${shown} od ${rows().length} vozača`;
    }

    async function choose(id) {
        if (!id) return;
        rows().forEach(row => row.classList.toggle("selected", row.dataset.driverId === id));
        const url = new URL(window.location.href);
        url.searchParams.set("driver", id);
        history.replaceState(null, "", url);

        loading?.abort();
        const controller = new AbortController();
        loading = controller;
        const panel = $("driverDetails");
        panel?.setAttribute("aria-busy", "true");
        try {
            const response = await fetch(`/drivers?handler=Panel&id=${encodeURIComponent(id)}`, { credentials: "same-origin", signal: controller.signal });
            if (!response.ok) throw new Error(`Detalji vozača nisu učitani (${response.status}).`);
            if (panel) panel.innerHTML = await response.text();
            window.lucide?.createIcons?.();
        } catch (error) {
            if (error.name !== "AbortError") window.ProMapCargo?.toast?.show({ title: "Vozači", text: error.message }, "warning");
        } finally {
            panel?.removeAttribute("aria-busy");
        }
    }

    root.addEventListener("click", event => {
        const row = event.target.closest("tr[data-driver-id]");
        if (row && !event.target.closest("a")) choose(row.dataset.driverId);
    });
    root.addEventListener("dblclick", event => {
        const row = event.target.closest("tr[data-driver-id]");
        if (row) window.location.href = `/drivers/details/${encodeURIComponent(row.dataset.driverId)}`;
    });
    root.addEventListener("keydown", event => {
        const row = event.target.closest("tr[data-driver-id]");
        if (row && (event.key === "Enter" || event.key === " ")) {
            event.preventDefault();
            choose(row.dataset.driverId);
        }
    });
    $("driverSearch")?.addEventListener("input", applyFilter);
    $("driverStatusFilter")?.addEventListener("change", applyFilter);
    $("driverGpsFilter")?.addEventListener("change", applyFilter);
})();