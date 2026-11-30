(() => {
    "use strict";

    // Transportni nalozi. The server renders the counters, the filters' choices, the table and
    // the chosen order's panel (Pages/Orders/Index.cshtml, _OrderPanel.cshtml). This script only
    // filters the rows by their data-* attributes, shows them a page at a time and loads another
    // order's panel (?handler=Panel). An order is written in the form /orders/new.

    const root = document.querySelector('[data-module="orders"]');
    if (!root) return;

    const $ = id => document.getElementById(id);
    // Search, filters, status chips and paging: js/core/live-search.js (data-live-* on the page).
    const rows = () => [...root.querySelectorAll("tr[data-order-id]")];
    const toast = window.ProMapCargo?.toast;
    let loading = null;

    async function choose(id) {
        rows().forEach(row => row.classList.toggle("selected", row.dataset.orderId === id));
        const url = new URL(window.location.href);
        url.searchParams.set("order", id);
        history.replaceState(null, "", url);
        $("ordersRefresh")?.setAttribute("href", `/orders?order=${encodeURIComponent(id)}`);

        loading?.abort();
        const controller = new AbortController();
        loading = controller;
        const panel = $("orderDetails");
        panel?.setAttribute("aria-busy", "true");
        try {
            const response = await fetch(`/orders?handler=Panel&id=${encodeURIComponent(id)}`, { credentials: "same-origin", signal: controller.signal });
            if (!response.ok) throw new Error(`Detalji naloga nisu učitani (${response.status}).`);
            if (panel) panel.innerHTML = await response.text();
        } catch (error) {
            if (error.name !== "AbortError") toast?.show({ title: "Nalozi", text: error.message }, "warning");
        } finally {
            if (loading === controller) panel?.removeAttribute("aria-busy");
        }
    }

    $("ordersTableBody")?.addEventListener("click", event => {
        const row = event.target.closest("tr[data-order-id]");
        if (row && !event.target.closest("a")) choose(row.dataset.orderId);
    });
    $("ordersTableBody")?.addEventListener("keydown", event => {
        if (event.target.matches("tr[data-order-id]") && (event.key === "Enter" || event.key === " ")) {
            event.preventDefault();
            choose(event.target.dataset.orderId);
        }
    });

    if (root.dataset.selected) $("ordersRefresh")?.setAttribute("href", `/orders?order=${encodeURIComponent(root.dataset.selected)}`);
})();
