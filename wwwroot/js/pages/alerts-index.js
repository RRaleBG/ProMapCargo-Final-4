(() => {
    "use strict";

    // Upozorenja. The server renders the counters, the list and the chosen alert's panel
    // (Pages/Alerts/Index.cshtml, _AlertPanel.cshtml). This script only filters the rows by
    // their data-* attributes, loads another alert's panel (?handler=Panel) and sends the
    // panel's status buttons to /api/alerts/{id}/status; after a change the page is read
    // again, on the same alert and filters.

    const root = document.querySelector('[data-module="alerts"]');
    if (!root) return;

    const $ = id => document.getElementById(id);
    const http = window.ProMapCargo.http;
    const toast = window.ProMapCargo?.toast;
    const rows = [...root.querySelectorAll(".pm-alert-row[data-alert-id]")];
    const panel = $("alertDetails");
    const search = $("alertsSearch");
    const severity = $("alertsSeverity");
    const category = $("alertsCategory");
    const status = $("alertsStatus");
    let loading = null;

    const chosen = () => panel.querySelector("[data-panel-alert]")?.dataset.panelAlert || "";

    // The page with the chosen alert and the filters; "Otvorena" is the status the page opens with.
    function address() {
        const query = new URLSearchParams();
        if (chosen()) query.set("alert", chosen());
        if (status.value !== "open") query.set("status", status.value || "all");
        if (severity.value) query.set("severity", severity.value);
        if (category.value) query.set("category", category.value);
        if (search.value.trim()) query.set("q", search.value.trim());
        const text = query.toString();
        return text ? `/alerts?${text}` : "/alerts";
    }

    // Keeps the choice in the address, so "Osveži" and a status change come back to it.
    function remember() {
        history.replaceState(null, "", address());
        $("alertsRefresh").setAttribute("href", address());
    }

    function filter() {
        const text = search.value.trim().toLowerCase();
        let shown = 0;
        rows.forEach(row => {
            const visible = (!severity.value || row.dataset.severity === severity.value)
                && (!category.value || row.dataset.category === category.value)
                && (!status.value || row.dataset.status === status.value)
                && (!text || row.dataset.search.includes(text));
            row.hidden = !visible;
            if (visible) shown++;
        });
        $("alertsResultCount").textContent = `${shown} od ${rows.length}`;
        if ($("alertsEmpty")) $("alertsEmpty").hidden = shown > 0;
        remember();
    }

    function mark(id) {
        rows.forEach(row => {
            const selected = row.dataset.alertId === id;
            row.classList.toggle("selected", selected);
            row.setAttribute("aria-pressed", String(selected));
        });
    }

    async function choose(id) {
        if (!id || id === chosen()) return;
        mark(id);
        loading?.abort();
        const controller = new AbortController();
        loading = controller;
        panel.setAttribute("aria-busy", "true");
        try {
            const response = await fetch(`/alerts?handler=Panel&id=${encodeURIComponent(id)}`, { credentials: "same-origin", signal: controller.signal });
            if (!response.ok) throw new Error(`Detalji upozorenja nisu učitani (${response.status}).`);
            panel.innerHTML = await response.text();
            remember();
            // Under 1200 px the panel is below the list.
            if (window.matchMedia("(max-width: 1200px)").matches) panel.closest(".pm-alerts-card").scrollIntoView({ behavior: "smooth", block: "start" });
        } catch (error) {
            if (error.name === "AbortError") return;
            mark(chosen());
            toast?.show({ title: "Upozorenja", text: error.message }, "warning");
        } finally {
            if (loading === controller) panel.removeAttribute("aria-busy");
        }
    }

    async function setStatus(button) {
        const id = chosen();
        if (!id || button.disabled) return;
        const buttons = [...panel.querySelectorAll("[data-alert-status]")];
        buttons.forEach(item => { item.disabled = true; });
        try {
            await http.post(`/api/alerts/${encodeURIComponent(id)}/status`, { status: button.dataset.alertStatus });
            window.location.assign(address());
        } catch (error) {
            toast?.show({ title: "Izmena nije sačuvana", text: error?.message || "Pokušajte ponovo." }, "danger");
            buttons.forEach(item => { item.disabled = false; });
        }
    }

    root.addEventListener("click", event => {
        const on = selector => event.target.closest(selector);
        let target;
        if ((target = on("[data-alert-status]"))) setStatus(target);
        else if (on("#alertsClearResolved")) {
            // Resolved alerts stay in the database (audit); this only takes them out of the list.
            status.value = "open";
            filter();
        }
        else if ((target = on(".pm-alert-row[data-alert-id]"))) choose(target.dataset.alertId);
    });

    root.addEventListener("keydown", event => {
        if ((event.key === "Enter" || event.key === " ") && event.target.matches(".pm-alert-row[data-alert-id]")) {
            event.preventDefault();
            choose(event.target.dataset.alertId);
        }
    });

    search.addEventListener("input", filter);
    [severity, category, status].forEach(select => select.addEventListener("change", filter));

    // The browser may restore other values into the form on "back"; the list follows the form.
    filter();
})();
