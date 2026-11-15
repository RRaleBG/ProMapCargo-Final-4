(() => {
    "use strict";

    // Usklađenost. The server renders the counters, the vehicle cards and the chosen vehicle's
    // panel (Pages/Compliance/Index.cshtml, _CompliancePanel.cshtml). This script only filters
    // the cards by their data-* attributes, loads another vehicle's panel (?handler=Panel),
    // opens the modals (an edit form is filled from the data-* attributes of its button) and
    // sends their forms to /api/compliance; after a save the page is read again.

    const root = document.querySelector('[data-module="compliance"]');
    if (!root) return;

    const $ = id => document.getElementById(id);
    const http = window.ProMapCargo.http;
    const toast = window.ProMapCargo?.toast;
    const cards = [...root.querySelectorAll(".vehicle-card[data-vehicle-id]")];
    let status = "all";
    let loading = null;

    // The vehicle in the panel: data-panel-vehicle, data-registration, data-odometer, data-trailer.
    const vehicle = () => root.querySelector("[data-panel-vehicle]")?.dataset;
    const address = () => {
        const id = vehicle()?.panelVehicle;
        const tab = root.querySelector(".detail-tab.active")?.dataset.tab || "documents";
        return id ? `/compliance?vehicle=${encodeURIComponent(id)}&tab=${encodeURIComponent(tab)}` : "/compliance";
    };

    // Keeps the chosen vehicle and tab in the address, so "Osveži" and a save come back to them.
    function remember() {
        history.replaceState(null, "", address());
        $("refreshCompliance")?.setAttribute("href", address());
    }

    // ---- Vehicle list ----

    function filter() {
        const text = ($("vehicleSearch").value || "").trim().toLowerCase();
        const type = $("vehicleTypeFilter").value;
        let shown = 0;
        cards.forEach(card => {
            const visible = (status === "all" || card.dataset.status === status)
                && (type === "all" || card.dataset.type === type)
                && (!text || card.dataset.search.includes(text));
            card.hidden = !visible;
            if (visible) shown++;
        });
        $("visibleVehicleCount").textContent = `${shown} od ${cards.length}`;
        $("vehicleListEmpty").hidden = shown > 0;
    }

    async function choose(id) {
        if (!id || id === vehicle()?.panelVehicle) return;
        cards.forEach(card => {
            const selected = card.dataset.vehicleId === id;
            card.classList.toggle("selected", selected);
            card.setAttribute("aria-pressed", String(selected));
        });

        loading?.abort();
        const controller = new AbortController();
        loading = controller;
        const panel = $("vehicleDetailPanel");
        const tab = root.querySelector(".detail-tab.active")?.dataset.tab || "documents";
        panel.setAttribute("aria-busy", "true");
        try {
            const response = await fetch(`/compliance?handler=Panel&id=${encodeURIComponent(id)}&tab=${encodeURIComponent(tab)}`, { credentials: "same-origin", signal: controller.signal });
            if (!response.ok) throw new Error(`Detalji vozila nisu učitani (${response.status}).`);
            panel.innerHTML = await response.text();
            remember();
            if (window.matchMedia("(max-width: 1100px)").matches) panel.scrollIntoView({ behavior: "smooth", block: "start" });
        } catch (error) {
            if (error.name !== "AbortError") toast?.show({ title: "Usklađenost", text: error.message }, "warning");
        } finally {
            if (loading === controller) panel.removeAttribute("aria-busy");
        }
    }

    function showTab(tab) {
        root.querySelectorAll(".detail-tab").forEach(item => {
            item.classList.toggle("active", item === tab);
            item.setAttribute("aria-selected", String(item === tab));
            item.tabIndex = item === tab ? 0 : -1;
        });
        root.querySelectorAll(".detail-tab-content").forEach(content => content.classList.toggle("active", content.dataset.content === tab.dataset.tab));
        remember();
    }

    // ---- Modals ----

    function openModal(modal, focus) {
        const message = modal.querySelector(".compliance-save-status");
        message.hidden = true;
        message.className = "compliance-save-status";
        modal.classList.add("open");
        modal.setAttribute("aria-hidden", "false");
        document.body.classList.add("pm-modal-open");
        window.setTimeout(() => focus?.focus(), 50);
    }

    function closeModals() {
        document.querySelectorAll(".compliance-modal.open").forEach(modal => {
            modal.classList.remove("open");
            modal.setAttribute("aria-hidden", "true");
        });
        document.body.classList.remove("pm-modal-open");
    }

    function fileNote(title, hint) {
        $("documentFileTitle").textContent = title;
        $("documentFileHint").textContent = hint;
    }

    // data: the attributes of a document's edit button, or { type } for a new document.
    function openDocument(data = {}) {
        if (!vehicle()) return;
        const form = $("documentForm");
        form.reset();
        // Not data-document-id: that marks the edit buttons the click handler looks for.
        form.dataset.editing = data.documentId || "";
        $("documentType").value = data.type || "";
        $("documentNumber").value = data.number || "";
        $("documentIssueDate").value = data.issueDate || "";
        $("documentExpiryDate").value = data.expiryDate || "";
        $("documentIssuer").value = data.issuer || "";
        $("documentNote").value = data.note || "";
        $("documentModalTitle").textContent = data.documentId ? "Izmena dokumenta" : "Novi dokument";
        form.querySelector('[type="submit"]').textContent = data.documentId ? "Sačuvaj izmene" : "Sačuvaj dokument";
        if (data.hasFile) fileNote("Postojeći dokument je sačuvan", "Izaberite novi fajl samo ako želite da ga zamenite.");
        else fileNote("Dodaj dokument", "PDF, JPG ili PNG");
        openModal($("documentModal"), $("documentType"));
    }

    // A missing or expired mandatory document: correct the entered one, or enter a new one of that type.
    function fixDocument(button) {
        const entered = button.dataset.fixDocument && root.querySelector(`[data-document-id="${button.dataset.fixDocument}"]`);
        openDocument(entered ? entered.dataset : { type: button.dataset.fixType });
    }

    // data: the attributes of the button, "＋ Novi servis" (data-new-log) or a row's edit button (data-edit-log).
    function openLog(data) {
        if (!vehicle()) return;
        const form = $("logForm");
        const kind = data.newLog || data.form;
        form.reset();
        form.dataset.entryId = data.editLog || "";
        form.dataset.kind = data.kind;
        form.querySelectorAll("[data-forms]").forEach(field => { field.hidden = !field.dataset.forms.split(" ").includes(kind); });
        $("logModalTitle").textContent = data.modalTitle;
        form.querySelector('[type="submit"]').textContent = data.editLog ? "Sačuvaj izmene" : "Sačuvaj";
        $("logKind").value = kind === "service" ? data.kind : "ServiceMinor";
        $("logSeverity").value = data.severity || "Warning";
        $("logTitle").value = data.title || "";
        $("logDate").value = data.occurred || root.dataset.now;
        $("logOdometer").value = data.editLog ? data.odometer || "" : vehicle().odometer || "";
        $("logCost").value = data.cost || "";
        $("logCurrency").textContent = data.currency || "EUR";
        $("logWorkshop").value = data.workshop || "";
        // A new repair or fault is open until it is marked as done.
        $("logCompleted").value = data.editLog && !data.open ? "true" : "false";
        $("logDescription").value = data.description || "";
        openModal($("logModal"), $("logTitle"));
    }

    // The date field shows Europe/Belgrade time (as the page does), whatever zone the browser is in.
    function belgradeInstant(value) {
        if (!value) return null;
        const wall = Date.parse(value + ":00Z");
        const shown = new Date(wall).toLocaleString("sv-SE", { timeZone: "Europe/Belgrade" }).replace(" ", "T");
        return new Date(wall - (Date.parse(shown + "Z") - wall)).toISOString();
    }

    // ---- Saving ----

    // Sends a modal's form; the page is read again afterwards, on the same vehicle and tab.
    async function send(form, method, url, body) {
        const button = form.querySelector('[type="submit"]');
        const message = form.querySelector(".compliance-save-status");
        if (button.disabled) return;
        button.disabled = true;
        message.hidden = false;
        message.className = "compliance-save-status";
        message.textContent = "Čuvanje…";
        try {
            await http.request(url, { method, body, timeoutMs: 30000 });
            window.location.assign(address());
        } catch (error) {
            message.className = "compliance-save-status compliance-save-status-error";
            message.textContent = error?.message || "Čuvanje nije uspelo. Pokušajte ponovo.";
            toast?.show({ title: "Čuvanje nije uspelo", text: message.textContent }, "danger");
            button.disabled = false;
        }
    }

    $("documentForm").addEventListener("submit", event => {
        event.preventDefault();
        const form = event.currentTarget;
        const id = vehicle()?.panelVehicle;
        if (!id) return;
        // Fields left empty are not sent (the API reads a missing field as "not entered").
        const body = new FormData(form);
        [...body.entries()].forEach(([name, value]) => {
            if (value instanceof File ? value.size === 0 : value.trim() === "") body.delete(name);
        });
        const documentId = form.dataset.editing;
        send(form, documentId ? "PUT" : "POST", `/api/compliance/vehicles/${id}/documents${documentId ? `/${documentId}` : ""}`, body);
    });

    $("logForm").addEventListener("submit", event => {
        event.preventDefault();
        const form = event.currentTarget;
        const id = vehicle()?.panelVehicle;
        if (!id) return;
        const shown = name => !$(name + "Field").hidden;
        const text = name => $(name).value.trim() || null;
        const number = name => $(name).value === "" ? null : Number($(name).value);
        const entryId = form.dataset.entryId;
        send(form, entryId ? "PUT" : "POST", `/api/compliance/vehicles/${id}/log${entryId ? `/${entryId}` : ""}`, {
            kind: shown("logKind") ? $("logKind").value : form.dataset.kind,
            title: text("logTitle"),
            description: text("logDescription"),
            occurredAt: belgradeInstant($("logDate").value),
            odometerKm: shown("logOdometer") ? number("logOdometer") : null,
            cost: shown("logCost") ? number("logCost") : null,
            severity: shown("logSeverity") ? $("logSeverity").value : null,
            workshop: shown("logWorkshop") ? text("logWorkshop") : null,
            completed: shown("logCompleted") ? $("logCompleted").value === "true" : true,
        });
    });

    $("trailerForm").addEventListener("submit", event => {
        event.preventDefault();
        const id = vehicle()?.panelVehicle;
        if (id) send(event.currentTarget, "POST", `/api/compliance/vehicles/${id}/trailer`, { trailerId: $("trailerSelect").value || null });
    });

    async function resolve(button) {
        if (button.disabled) return;
        button.disabled = true;
        try {
            await http.post(`/api/compliance/log/${button.dataset.resolve}/resolve`);
            window.location.assign(address());
        } catch (error) {
            toast?.show({ title: "Greška", text: error?.message || "Izmena nije sačuvana." }, "danger");
            button.disabled = false;
        }
    }

    // ---- Events ----

    document.addEventListener("click", event => {
        const on = selector => event.target.closest(selector);
        let target;
        if (on("[data-close-modal]")) closeModals();
        else if ((target = on("[data-status-filter]"))) {
            root.querySelectorAll("[data-status-filter]").forEach(item => {
                item.classList.toggle("active", item === target);
                item.setAttribute("aria-pressed", String(item === target));
            });
            status = target.dataset.statusFilter;
            filter();
        }
        else if (on("#showBlockedVehicles")) root.querySelector('[data-status-filter="blocked"]')?.click();
        else if ((target = on(".detail-tab"))) showTab(target);
        else if (on("[data-new-document]")) openDocument();
        else if ((target = on("[data-document-id]"))) openDocument(target.dataset);
        else if ((target = on("[data-fix-type]"))) fixDocument(target);
        else if ((target = on("[data-new-log], [data-edit-log]"))) openLog(target.dataset);
        else if ((target = on("[data-resolve]"))) resolve(target);
        else if (on("[data-change-trailer]")) {
            $("trailerSelect").value = vehicle()?.trailer || "";
            openModal($("trailerModal"), $("trailerSelect"));
        }
        else if ((target = on(".vehicle-card[data-vehicle-id]"))) choose(target.dataset.vehicleId);
    });

    document.addEventListener("keydown", event => {
        if (event.key === "Escape") closeModals();
        if ((event.key === "Enter" || event.key === " ") && event.target.matches(".vehicle-card[data-vehicle-id]")) {
            event.preventDefault();
            choose(event.target.dataset.vehicleId);
        }
    });

    $("vehicleSearch").addEventListener("input", filter);
    $("vehicleTypeFilter").addEventListener("change", filter);
    $("documentFile").addEventListener("change", event => {
        const file = event.target.files[0];
        if (file) fileNote(file.name, "spremno za slanje");
    });

    remember();
})();
