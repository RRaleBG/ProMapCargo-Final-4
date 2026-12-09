(() => {
    "use strict";

    // Upozorenja. The server renders the counters, the list and the chosen alert's panel
    // (Pages/Alerts/Index.cshtml, _AlertPanel.cshtml). This script only filters the rows by
    // their data-* attributes and loads another alert's panel (?handler=Panel). The panel's
    // status buttons are a form to the page model (handler Status); the script only adds the
    // filters to it, so the page comes back on the same alert and filters.

    const root = document.querySelector('[data-module="alerts"]');
    if (!root) return;

    const $ = id => document.getElementById(id);
    const toast = window.ProMapCargo?.toast;
    const rows = [...root.querySelectorAll(".pm-alert-row[data-alert-id]")];
    const panel = $("alertDetails");
    const search = $("alertsSearch");
    const severity = $("alertsSeverity");
    const category = $("alertsCategory");
    const status = $("alertsStatus");
    let loading = null;

    const chosen = () => panel.querySelector("[data-panel-alert]")?.dataset.panelAlert || "";

    // The page with the chosen alert and the filters; an empty status means all statuses.
    function address() {
        const query = new URLSearchParams();
        if (chosen()) query.set("alert", chosen());
        if (status.value) query.set("status", status.value);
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

    // The status form takes the filters along (the server redirects back with them).
    root.addEventListener("submit", event => {
        const form = event.target.closest("[data-alert-status-form]");
        if (!form) return;
        form.elements.status.value = status.value;
        form.elements.severity.value = severity.value;
        form.elements.category.value = category.value;
        form.elements.q.value = search.value.trim();
        setTimeout(() => form.querySelectorAll("button").forEach(item => { item.disabled = true; }));
    });

    root.addEventListener("click", event => {
        const on = selector => event.target.closest(selector);
        let target;
        if (on("#alertsClearResolved")) {
            // Resolved alerts stay in the database (audit); this only takes them out of the list.
            window.jQuery(status).val("open").trigger("change");
        }
        else if ((target = on(".pm-alert-row[data-alert-id]"))) choose(target.dataset.alertId);
    });

    root.addEventListener("keydown", event => {
        if ((event.key === "Enter" || event.key === " ") && event.target.matches(".pm-alert-row[data-alert-id]")) {
            event.preventDefault();
            choose(event.target.dataset.alertId);
        }
    });

    // Search and filters: js/core/live-search.js; the address keeps the choice after every change.
    window.jQuery?.(root).on("live:filtered", remember);
    remember();
})();
