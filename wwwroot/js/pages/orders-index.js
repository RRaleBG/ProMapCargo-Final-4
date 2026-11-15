(() => {
    "use strict";

    // Transportni nalozi. The server renders the counters, the filters' choices, the table and
    // the chosen order's panel (Pages/Orders/Index.cshtml, _OrderPanel.cshtml). This script only
    // filters the rows by their data-* attributes, shows them a page at a time and loads another
    // order's panel (?handler=Panel). An order is written in the form /orders/new.

    const root = document.querySelector('[data-module="orders"]');
    if (!root) return;

    const PAGE_SIZE = 10;
    const $ = id => document.getElementById(id);
    const rows = [...root.querySelectorAll("tr[data-order-id]")];
    const chips = [...root.querySelectorAll(".pm-orders-status-chip")];
    const filters = ["orderSearch", "orderCustomer", "orderPickup", "orderStatus", "orderDate"].map($);
    const toast = window.ProMapCargo?.toast;
    let chip = "all";
    let page = 1;
    let loading = null;

    function matches(row) {
        const [search, customer, pickup, status, date] = filters.map(input => input?.value || "");
        const data = row.dataset;
        return (!search || data.search.includes(search.trim().toLowerCase()))
            && (!customer || data.customer === customer)
            && (!pickup || data.pickup === pickup)
            && (!status || data.group === status)
            && (chip === "all" || data.group === chip)
            && (!date || data.when.split(" ").includes(date));
    }

    // Rows that pass the filters, one page of them visible.
    function show() {
        const found = rows.filter(matches);
        const pages = Math.max(1, Math.ceil(found.length / PAGE_SIZE));
        page = Math.min(Math.max(1, page), pages);
        const from = (page - 1) * PAGE_SIZE;
        const visible = found.slice(from, from + PAGE_SIZE);
        rows.forEach(row => { row.hidden = !visible.includes(row); });

        $("visibleOrderCount").textContent = String(found.length);
        if (rows.length > 0) $("ordersEmpty").style.display = found.length === 0 ? "block" : "none";
        $("ordersPaginationInfo").textContent = `Prikaz ${found.length === 0 ? 0 : from + 1}–${from + visible.length} od ${found.length} naloga`;

        const button = (target, label, off, active) =>
            `<button type="button" class="pm-pagination-btn${active ? " active" : ""}" data-page="${target}"${off ? " disabled" : ""}>${label}</button>`;
        let html = button(page - 1, "‹", page === 1);
        for (let number = 1; number <= pages; number++) html += button(number, number, false, number === page);
        $("ordersPagination").innerHTML = html + button(page + 1, "›", page === pages);
    }

    function filter() {
        page = 1;
        show();
    }

    async function choose(id) {
        rows.forEach(row => row.classList.toggle("selected", row.dataset.orderId === id));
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

    filters.forEach(input => input?.addEventListener(input.tagName === "SELECT" ? "change" : "input", filter));
    $("applyFilters")?.addEventListener("click", filter);
    $("resetFilters")?.addEventListener("click", () => {
        filters.forEach(input => { if (input) input.value = ""; });
        chip = "all";
        chips.forEach(item => item.classList.toggle("active", item.dataset.status === "all"));
        filter();
    });
    chips.forEach(item => item.addEventListener("click", () => {
        chip = item.dataset.status || "all";
        chips.forEach(other => other.classList.toggle("active", other === item));
        filter();
    }));
    $("ordersPagination")?.addEventListener("click", event => {
        const button = event.target.closest("[data-page]");
        if (!button || button.disabled) return;
        page = Number(button.dataset.page);
        show();
    });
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
    show();
})();
