(() => {
    "use strict";

    // Ture. The server renders counters, table and the trip in the modal (?handler=Details,
    // Pages/Trips/_TripDetails.cshtml). This script only filters the table and opens the modal.

    const root = document.getElementById("tripsPage");
    if (!root) return;

    const $ = id => document.getElementById(id);
    const modal = $("tripDetailsModal");
    const body = $("tripDetailsBody");
    const state = { filter: "all", loading: null };

    function applyFilter() {
        const text = ($("tripsSearch")?.value || "").trim().toLowerCase();
        let shown = 0;
        root.querySelectorAll("tr[data-trip-id]").forEach(row => {
            const visible = (state.filter === "all" || row.dataset.tripStatus === state.filter) && (!text || (row.dataset.tripSearch || "").includes(text));
            row.hidden = !visible;
            if (visible) shown++;
        });
        const count = $("tripsResultCount");
        if (count) count.textContent = `${shown} tura`;
    }

    function setFilter(filter) {
        state.filter = filter;
        root.querySelectorAll("[data-trip-filter]").forEach(button => {
            const active = button.dataset.tripFilter === filter;
            button.classList.toggle("pm-trip-filter--active", active);
            button.setAttribute("aria-pressed", String(active));
        });
        applyFilter();
    }

    function closeModal() {
        if (!modal) return;
        modal.hidden = true;
        modal.classList.remove("open");
        modal.setAttribute("aria-hidden", "true");
        document.body.classList.remove("pm-modal-open");
        const url = new URL(window.location.href);
        url.searchParams.delete("trip");
        history.replaceState(null, "", url);
    }

    async function openTrip(id) {
        if (!id || !modal || !body) return;
        modal.hidden = false;
        modal.classList.add("open");
        modal.setAttribute("aria-hidden", "false");
        document.body.classList.add("pm-modal-open");
        body.innerHTML = '<div class="pm-trip-detail-loading">Učitavanje detalja ture…</div>';
        const link = $("tripDetailOpenPage");
        if (link) link.href = `/trips/details/${encodeURIComponent(id)}`;
        const url = new URL(window.location.href);
        url.searchParams.set("trip", id);
        history.replaceState(null, "", url);

        state.loading?.abort();
        const controller = new AbortController();
        state.loading = controller;
        try {
            const response = await fetch(`/trips?handler=Details&id=${encodeURIComponent(id)}`, { credentials: "same-origin", signal: controller.signal });
            if (!response.ok) throw new Error(response.status === 404 ? "Tura nije pronađena ili nemate pristup." : `Detalji ture nisu učitani (${response.status}).`);
            body.innerHTML = await response.text();
            window.lucide?.createIcons?.();
        } catch (error) {
            if (error.name !== "AbortError") body.innerHTML = `<div class="pm-trip-error" role="alert">${error.message}</div>`;
        }
    }

    root.addEventListener("click", event => {
        const filter = event.target.closest("[data-trip-filter]");
        if (filter) {
            setFilter(filter.dataset.tripFilter);
            return;
        }
        if (event.target.closest("[data-modal-close]")) {
            closeModal();
            return;
        }
        const row = event.target.closest("tr[data-trip-id]");
        if (row && !event.target.closest("a")) openTrip(row.dataset.tripId);
    });
    root.addEventListener("keydown", event => {
        const row = event.target.closest("tr[data-trip-id]");
        if (row && (event.key === "Enter" || event.key === " ")) {
            event.preventDefault();
            openTrip(row.dataset.tripId);
        }
    });
    document.addEventListener("keydown", event => {
        if (event.key === "Escape" && modal && !modal.hidden) closeModal();
    });
    $("tripsSearch")?.addEventListener("input", applyFilter);

    if (root.dataset.openTrip) openTrip(root.dataset.openTrip);
})();