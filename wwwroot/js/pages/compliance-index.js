(() => {
    "use strict";

    // Compliance from the database (/api/compliance): vehicles and trailers with their
    // documents and validity, service, repairs, faults, notes, trailer and history.
    // "Novi dokument" uploads the document; service, repair, fault and note entries and
    // the trailer change are saved from the two small modals.

    const root = document.querySelector('[data-module="compliance"]');
    if (!root) {
        return;
    }

    const $ = id => document.getElementById(id);

    const STATUS_BADGE = {
        blocked: ["status-danger", "BLOCKED"],
        expiring: ["status-warning", "EXPIRING"],
        compliant: ["status-success", "COMPLIANT"]
    };

    const STATE_TEXT = {
        valid: ["status-good-text", "Validno"],
        expiring: ["status-warning-text", "Ističe"],
        expired: ["status-danger-text", "Isteklo"],
        missing: ["status-danger-text", "Nedostaje"],
        none: ["status-good-text", "—"]
    };

    const DOC_ICON = {
        registration: ["document-icon-green", "▣"],
        "euro-truck": ["document-icon-green", "E6"],
        "euro-trailer": ["document-icon-green", "EU"],
        technical: ["document-icon-purple", "TP"],
        tir: ["document-icon-red", "TIR"],
        license: ["document-icon-blue", "LIC"],
        tachograph: ["document-icon-cyan", "TH"],
        fire: ["document-icon-orange", "PP"]
    };

    const LOG_FORMS = {
        service: { kicker: "MAINTENANCE", title: "Novi servis", kinds: true, severity: false, cost: true, odometer: true, workshop: true, completed: false },
        repair: { kicker: "REPAIRS", title: "Nova popravka", kind: "Repair", severity: false, cost: true, odometer: true, workshop: true, completed: true },
        fault: { kicker: "FAULT MONITORING", title: "Prijava greške", kind: "Fault", severity: true, cost: false, odometer: true, workshop: false, completed: true },
        note: { kicker: "NOTES", title: "Nova napomena", kind: "Note", severity: false, cost: false, odometer: false, workshop: false, completed: false }
    };

    const state = {
        data: null,
        status: "all",
        selectedId: null,
        logForm: null,
        documentId: null,
        logEntryId: null
    };

    // ---- Helpers ----

    function escapeHtml(value) {
        return String(value ?? "")
            .replaceAll("&", "&amp;")
            .replaceAll("<", "&lt;")
            .replaceAll(">", "&gt;")
            .replaceAll('"', "&quot;");
    }

    function date(iso) {
        if (!iso) return "—";
        const d = new Date(iso.length === 10 ? iso + "T00:00:00" : iso);
        return d.toLocaleDateString("sr-Latn-RS", { day: "2-digit", month: "2-digit", year: "numeric" });
    }

    function time(iso) {
        return iso ? new Date(iso).toLocaleTimeString("sr-Latn-RS", { hour: "2-digit", minute: "2-digit" }) : "";
    }

    function daysLeft(iso) {
        if (!iso) return null;
        const today = new Date(new Date().toDateString());
        return Math.round((new Date(iso + "T00:00:00") - today) / 86400000);
    }

    function daysText(days) {
        if (days === null) return "—";
        if (days < 0) return `isteklo pre ${-days} d`;
        return days === 1 ? "1 dan" : `${days} dana`;
    }

    function money(value) {
        return value == null ? "—" : `${Number(value).toLocaleString("sr-RS", { maximumFractionDigits: 2 })} €`;
    }

    function selected() {
        return state.data?.vehicles.find(vehicle => vehicle.id === state.selectedId) || null;
    }

    function showToast(title, message, type = "success") {
        window.ProMapCargo?.toast?.show({ title, text: message }, type);
    }

    async function request(url, options = {}) {
        const headers = new Headers(options.headers || {});
        headers.set("Accept", "application/json");
        const controller = new AbortController();
        const timeout = window.setTimeout(() => controller.abort(), 30000);
        try {
            const response = await ProMapCargo.initialData.fetch(url, {
                ...options,
                credentials: "same-origin",
                headers,
                signal: controller.signal
            });
            const contentType = response.headers.get("content-type") || "";
            const data = contentType.includes("json")
                ? await response.json().catch(() => null)
                : await response.text().catch(() => null);
            if (!response.ok) {
                const message = typeof data === "string" ? data : data?.detail || data?.message || data?.title;
                throw new Error(message || (response.status === 401 ? "Prijavite se ponovo." : `Greška ${response.status}.`));
            }
            return data;
        } catch (error) {
            if (error.name === "AbortError") {
                throw new Error("Server nije odgovorio u roku od 30 sekundi. Proverite podatke pre ponovnog slanja.");
            }
            throw error;
        } finally {
            window.clearTimeout(timeout);
        }
    }

    // ---- Vehicle list ----

    function cardHtml(vehicle) {
        const [badgeClass, badgeText] = STATUS_BADGE[vehicle.status];
        const cardClass = vehicle.status === "blocked" ? " vehicle-card-blocked" : vehicle.status === "expiring" ? " vehicle-card-expiring" : "";
        const registration = vehicle.registrationDoc;
        const registrationDays = daysLeft(registration.expiry);
        const detail = (label, item, text) => {
            const [cls, word] = STATE_TEXT[item.state] || STATE_TEXT.none;
            return `<div><span>${label}</span><strong class="${cls}">${escapeHtml(text ?? word)}</strong></div>`;
        };
        const displayName = vehicle.name && vehicle.name.toLowerCase() !== vehicle.registration.toLowerCase() ? vehicle.name : "";
        const search = [vehicle.registration, vehicle.make, vehicle.model, vehicle.vin, vehicle.name, vehicle.trailer?.registration].join(" ");
        const warning = vehicle.criticalCount > 0
            ? `<div class="vehicle-card-alert"><span>!</span>${vehicle.criticalCount} kritičn${vehicle.criticalCount === 1 ? "i dokument" : "a dokumenta"}</div>`
            : vehicle.expiringCount > 0
                ? `<div class="vehicle-card-warning"><span>!</span>${vehicle.expiringCount} dokument${vehicle.expiringCount === 1 ? "" : "a"} ističe u 30 dana</div>`
                : "";

        return `
            <article class="vehicle-card${cardClass}${vehicle.id === state.selectedId ? " selected" : ""}"
                     data-vehicle-id="${vehicle.id}" data-status="${vehicle.status}" data-type="${vehicle.type}" data-search="${escapeHtml(search)}"
                     role="button" tabindex="0" aria-pressed="${vehicle.id === state.selectedId}">
                <div class="vehicle-card-top">
                    <div class="vehicle-identity">
                        <div class="vehicle-avatar vehicle-avatar-truck">${vehicle.type === "trailer" ? "🚚" : "🚛"}</div>
                        <div>
                            <strong>${escapeHtml(vehicle.registration)}</strong>
                            <span>${escapeHtml([vehicle.make, vehicle.model].filter(Boolean).join(" ") || displayName)}</span>
                        </div>
                    </div>
                    <span class="status-badge ${badgeClass}">${badgeText}</span>
                </div>
                <div class="vehicle-card-details">
                    ${detail("Registracija", registration, registrationDays === null ? null : daysText(registrationDays))}
                    ${detail("Tehnički pregled", vehicle.technical)}
                    ${detail(vehicle.emissionClass ? vehicle.emissionClass.replace("euro", "Euro ") : "Euro", vehicle.euro)}
                    ${vehicle.type === "trailer" ? "" : detail("TIR", vehicle.tir, vehicle.tir.state === "none" ? "—" : null)}
                    ${vehicle.type === "trailer" ? "" : detail("Tahograf", vehicle.tachograph)}
                </div>
                ${vehicle.trailer ? `<div class="vehicle-trailer-line"><span>Prikolica</span><strong>${escapeHtml(vehicle.trailer.registration)} · ${escapeHtml([vehicle.trailer.make, vehicle.trailer.model].filter(Boolean).join(" "))}</strong></div>` : ""}
                ${warning}
            </article>`;
    }

    function renderList() {
        const query = ($("vehicleSearch").value || "").trim().toLowerCase();
        const type = $("vehicleTypeFilter").value;
        const vehicles = state.data.vehicles.filter(vehicle =>
            (state.status === "all" || vehicle.status === state.status)
            && (type === "all" || vehicle.type === type)
            && (!query || [vehicle.registration, vehicle.make, vehicle.model, vehicle.vin, vehicle.name, vehicle.trailer?.registration].join(" ").toLowerCase().includes(query)));

        $("vehicleList").innerHTML = vehicles.map(cardHtml).join("") ||
            '<article class="vehicle-card"><div class="vehicle-card-top"><div class="vehicle-identity"><div><strong>Nema vozila</strong><span>Promenite filter ili pretragu.</span></div></div></div></article>';
        $("visibleVehicleCount").textContent = `${vehicles.length} vozila`;
    }

    function renderSummary() {
        const kpi = state.data.kpi;
        $("totalVehicles").textContent = kpi.total;
        $("compliantVehicles").textContent = kpi.compliant;
        $("expiringVehicles").textContent = kpi.expiring;
        $("blockedVehicles").textContent = kpi.blocked;
        $("trailerCount").textContent = kpi.trailers;
        $("documentCount").textContent = kpi.documents;

        const counts = { all: state.data.vehicles.length };
        state.data.vehicles.forEach(vehicle => { counts[vehicle.status] = (counts[vehicle.status] || 0) + 1; });
        root.querySelectorAll("[data-status-filter]").forEach(button => {
            const counter = button.querySelector("span");
            if (counter) counter.textContent = counts[button.dataset.statusFilter] || 0;
        });

        const blocked = state.data.vehicles.filter(vehicle => vehicle.status === "blocked").length;
        $("criticalBanner").hidden = blocked === 0;
        $("criticalBannerTitle").textContent = `${blocked} vozila zahtevaju intervenciju`;

        const trailerSelect = $("trailerSelect");
        trailerSelect.innerHTML = '<option value="">Bez prikolice</option>';
        state.data.trailers.forEach(trailer => trailerSelect.add(new Option(`${trailer.registration} · ${[trailer.make, trailer.model].filter(Boolean).join(" ")}`, trailer.id)));
    }

    // ---- Detail panel ----

    function renderDetail() {
        const vehicle = selected();
        root.querySelectorAll(".vehicle-card").forEach(card => {
            const isSelected = card.dataset.vehicleId === state.selectedId;
            card.classList.toggle("selected", isSelected);
            card.setAttribute("aria-pressed", String(isSelected));
        });
        if (!vehicle) return;

        $("detailVehicleIcon").textContent = vehicle.type === "trailer" ? "🚚" : "🚛";
        $("detailVehicleTitle").textContent = vehicle.registration;
        $("detailVehicleSubtitle").textContent = [[vehicle.make, vehicle.model].filter(Boolean).join(" "), vehicle.vin ? "VIN " + vehicle.vin : null].filter(Boolean).join(" · ");
        const [badgeClass, badgeText] = STATUS_BADGE[vehicle.status];
        $("detailStatus").innerHTML = `<span class="status-badge ${badgeClass}">${badgeText}</span>`;

        const issues = vehicle.requirements.filter(item => item.state === "missing" || item.state === "expired");
        const lock = $("complianceLock");
        lock.hidden = vehicle.status !== "blocked";
        $("complianceLockText").textContent = vehicle.vehicleStatus === "OutOfService" ? "Vozilo je označeno kao van upotrebe." : "";
        $("complianceIssueList").innerHTML = issues.map(item => {
            const stateText = item.state === "expired" ? `Istekao ${date(item.expiry)}` : "Nedostaje";
            return `<li><span><strong>${escapeHtml(item.title)}</strong><small>${stateText}</small></span><button type="button" class="document-fix-button" data-requirement-type="${escapeHtml(item.type)}">Unesi</button></li>`;
        }).join("");
        $("repairCompliance").hidden = issues.length === 0;

        const counts = {
            documents: vehicle.documents.length,
            trailer: vehicle.trailer ? 1 : 0,
            service: vehicle.service.length,
            repairs: vehicle.repairs.length,
            faults: vehicle.faults.filter(item => item.status === "Open").length,
            notes: vehicle.notes.length
        };
        root.querySelectorAll("[data-tab-count]").forEach(counter => { counter.textContent = counts[counter.dataset.tabCount] ?? 0; });

        renderDocuments(vehicle);
        renderTrailer(vehicle);
        renderService(vehicle);
        renderRepairs(vehicle);
        renderFaults(vehicle);
        renderNotes(vehicle);
        renderHistory(vehicle);
        $("changeTrailer").hidden = vehicle.type === "trailer";
    }

    function renderDocuments(vehicle) {
        $("documentList").innerHTML = vehicle.documents.map(doc => {
            const [iconClass, icon] = DOC_ICON[doc.documentType] || ["document-icon-blue", "DOC"];
            const expired = doc.state === "expired";
            const rowClass = expired ? "document-expired" : "document-valid";
            const status = expired ? ["status-danger", "ISTEKLO"] : doc.state === "expiring" ? ["status-warning", "ISTIČE"] : ["status-success", "VALIDNO"];
            const file = doc.fileId ? `<a class="icon-action" href="/api/files/${doc.fileId}/inline" target="_blank" rel="noopener" aria-label="Pregled dokumenta ${escapeHtml(doc.title)}">◉</a>` : "";
            const action = `${file}<button type="button" class="icon-action" data-document-id="${doc.id}" aria-label="Izmeni dokument ${escapeHtml(doc.title)}" title="Izmeni dokument">✎</button>`;
            return `
                <article class="document-row ${rowClass}">
                    <div class="document-icon ${expired ? "document-icon-red" : iconClass}">${icon}</div>
                    <div class="document-main">
                        <div class="document-title-row">
                            <strong>${escapeHtml(doc.title)}</strong>
                            <span class="document-status ${status[0]}">${status[1]}</span>
                        </div>
                        <span class="document-meta">${escapeHtml([doc.number, doc.issuer].filter(Boolean).join(" · "))}</span>
                        <span class="document-expiry${expired ? " document-expired-text" : ""}">
                            ${expired ? "Istekao" : "Važi do"} <strong>${date(doc.expiryDate)}</strong>${expired ? "" : " · " + daysText(doc.daysLeft)}
                        </span>
                    </div>
                    <div class="document-actions">${action}</div>
                </article>`;
        }).join("") || '<article class="document-row"><div class="document-main"><strong>Nema unetih dokumenata</strong><span class="document-meta">Dodajte dokument dugmetom iznad.</span></div></article>';
    }

    function renderTrailer(vehicle) {
        if (vehicle.type === "trailer") {
            const tractor = state.data.vehicles.find(item => item.trailer?.id === vehicle.id);
            $("trailerContent").innerHTML = `<div class="trailer-history"><div class="subsection-heading"><h4>${tractor ? "Vuče je " + escapeHtml(tractor.registration) : "Prikolica trenutno nije povezana"}</h4></div></div>`;
            return;
        }

        const trailer = vehicle.trailer ? state.data.vehicles.find(item => item.id === vehicle.trailer.id) : null;
        const docState = trailer ? `${trailer.documents.filter(doc => doc.state === "valid" || doc.state === "expiring").length} / ${trailer.documents.length}` : "—";
        const [euroClass, euroText] = trailer ? STATE_TEXT[trailer.euro.state] : STATE_TEXT.none;
        const [regClass, regText] = trailer ? STATE_TEXT[trailer.registrationDoc.state] : STATE_TEXT.none;

        $("trailerContent").innerHTML = `
            <div class="combination-card">
                <div class="combination-vehicle">
                    <div class="combination-icon">🚛</div>
                    <span>${escapeHtml(vehicle.vehicleType === "Tractor" ? "TEGLJAČ" : "VOZILO")}</span>
                    <strong>${escapeHtml(vehicle.registration)}</strong>
                    <small>${escapeHtml([vehicle.make, vehicle.model].filter(Boolean).join(" "))}</small>
                </div>
                <div class="combination-connector">⇄</div>
                <div class="combination-vehicle">
                    <div class="combination-icon trailer-icon">🚚</div>
                    <span>POLUPRIKOLICA</span>
                    <strong>${escapeHtml(trailer?.registration || "—")}</strong>
                    <small>${escapeHtml(trailer ? [trailer.make, trailer.model].filter(Boolean).join(" ") : "bez prikolice")}</small>
                </div>
            </div>
            <div class="trailer-compliance-grid">
                <article class="trailer-info-card"><span>Euro potvrda</span><strong class="${euroClass}">${euroText.toUpperCase()}</strong><small>${trailer ? date(trailer.euro.expiry) : "—"}</small></article>
                <article class="trailer-info-card"><span>Registracija</span><strong class="${regClass}">${regText.toUpperCase()}</strong><small>${trailer ? daysText(daysLeft(trailer.registrationDoc.expiry)) : "—"}</small></article>
                <article class="trailer-info-card"><span>Dokumentacija</span><strong class="status-good-text">${docState}</strong><small>${trailer ? "važećih dokumenata" : "—"}</small></article>
            </div>
            <div class="trailer-history">
                <div class="subsection-heading"><h4>Istorija povezivanja</h4></div>
                <div class="timeline">
                    ${vehicle.trailerHistory.map(item => `
                        <div class="timeline-item">
                            <span class="timeline-dot"></span>
                            <div><strong>${date(item.assignedAt)}</strong><span>${escapeHtml(vehicle.registration)} → ${escapeHtml(item.trailer || "bez prikolice")}</span></div>
                        </div>`).join("") || '<div class="timeline-item"><span class="timeline-dot"></span><div><strong>—</strong><span>Nema promena prikolice</span></div></div>'}
                </div>
            </div>`;
    }

    function renderService(vehicle) {
        const minor = vehicle.service.find(item => item.kind === "ServiceMinor");
        const major = vehicle.service.find(item => item.kind === "ServiceMajor");
        const box = (label, item) => `<div><span>${label}</span><strong>${item ? date(item.occurredAt) : "—"}</strong><small>${item?.odometerKm ? item.odometerKm.toLocaleString("sr-RS") + " km" : "nema zapisa"}</small></div>`;
        $("serviceSummary").innerHTML = box("Mali servis", minor) + box("Veliki servis", major) +
            `<div><span>Trenutna km</span><strong>${vehicle.odometerKm ? vehicle.odometerKm.toLocaleString("sr-RS") + " km" : "—"}</strong><small>poslednje očitavanje</small></div>`;

        $("serviceList").innerHTML = vehicle.service.map(item => `
            <article class="service-row">
                <div class="service-type ${item.kind === "ServiceMajor" ? "service-large" : "service-small"}">${item.kind === "ServiceMajor" ? "V" : "M"}</div>
                <div>
                    <strong>${escapeHtml(item.title)}</strong>
                    <span>${date(item.occurredAt)}${item.odometerKm ? " · " + item.odometerKm.toLocaleString("sr-RS") + " km" : ""}${item.workshop ? " · " + escapeHtml(item.workshop) : ""}</span>
                </div>
                <div class="service-cost"><span>Trošak</span><strong>${money(item.cost)}</strong></div>
                <button type="button" class="icon-action" data-edit-log="${item.id}" aria-label="Izmeni servis ${escapeHtml(item.title)}" title="Izmeni servis">✎</button>
            </article>`).join("") || '<article class="service-row"><div><strong>Nema servisa</strong><span>Dodajte servis dugmetom iznad.</span></div></article>';
    }

    function renderRepairs(vehicle) {
        $("repairList").innerHTML = vehicle.repairs.map(item => {
            const open = item.status === "Open";
            return `
                <article class="repair-row ${open ? "repair-open" : "repair-completed"}">
                    <div class="repair-status-dot"></div>
                    <div class="repair-main">
                        <strong>${escapeHtml(item.title)}</strong>
                        <span>${date(item.occurredAt)} · ${open ? "otvoreno" : "završeno"}${item.workshop ? " · " + escapeHtml(item.workshop) : ""}</span>
                        <small>${escapeHtml(item.description || "")}</small>
                    </div>
                    <div class="repair-cost">
                        <span>${open ? "Status" : "Trošak"}</span>
                        <strong>${open ? "OTVORENO" : money(item.cost)}</strong>
                        <div class="compliance-row-actions">
                            <button type="button" class="icon-action" data-edit-log="${item.id}" aria-label="Izmeni popravku ${escapeHtml(item.title)}" title="Izmeni popravku">✎</button>
                            ${open ? `<button type="button" class="icon-action" data-resolve="${item.id}" aria-label="Označi popravku ${escapeHtml(item.title)} kao završenu" title="Označi kao završeno">✓</button>` : ""}
                        </div>
                    </div>
                </article>`;
        }).join("") || '<article class="repair-row"><div class="repair-main"><strong>Nema popravki</strong></div></article>';
    }

    function renderFaults(vehicle) {
        $("faultList").innerHTML = vehicle.faults.map(item => {
            const open = item.status === "Open";
            const level = open ? (item.severity === "Critical" ? "critical" : "warning") : "resolved";
            return `
                <article class="fault-row fault-${level}">
                    <div class="fault-level">${open ? item.severity.toUpperCase() : "RESOLVED"}</div>
                    <div class="fault-main">
                        <strong>${escapeHtml(item.title)}</strong>
                        <span>${date(item.occurredAt)} · ${time(item.occurredAt)}${!open && item.resolvedAt ? " · rešeno " + date(item.resolvedAt) : ""}</span>
                        <small>${escapeHtml(item.description || "")}</small>
                    </div>
                    <div class="compliance-row-actions">
                        <button type="button" class="icon-action" data-edit-log="${item.id}" aria-label="Izmeni grešku ${escapeHtml(item.title)}" title="Izmeni grešku">✎</button>
                        ${open
                            ? `<button type="button" class="fault-open-status" data-resolve="${item.id}" title="Označi kao rešeno">OPEN</button>`
                            : '<span class="fault-resolved-status">RESOLVED</span>'}
                    </div>
                </article>`;
        }).join("") || '<article class="fault-row fault-resolved"><div class="fault-main"><strong>Nema prijavljenih grešaka</strong></div></article>';
    }

    function renderNotes(vehicle) {
        $("notesList").innerHTML = vehicle.notes.map(item => `
            <article class="note-card">
                <div class="note-date">${date(item.occurredAt)}</div>
                <strong>${escapeHtml(item.title)}</strong>
                <span>Unos: ${escapeHtml(item.createdByName || "—")}${item.description ? " · " + escapeHtml(item.description) : ""}</span>
                <button type="button" class="icon-action" data-edit-log="${item.id}" aria-label="Izmeni napomenu ${escapeHtml(item.title)}" title="Izmeni napomenu">✎</button>
            </article>`).join("") || '<article class="note-card"><strong>Nema napomena</strong></article>';
    }

    function renderHistory(vehicle) {
        const dot = action => action.includes("Document") || action.includes("Create") ? "audit-green"
            : action.includes("Fault") || action.includes("Resolve") ? "audit-red" : "audit-blue";
        $("auditTimeline").innerHTML = vehicle.history.map(item => {
            let details = "";
            try {
                const value = item.newValueJson ? JSON.parse(item.newValueJson) : null;
                details = value ? Object.values(value).filter(v => v !== null && v !== "").join(" · ") : "";
            } catch { details = ""; }
            return `
                <article>
                    <div class="audit-dot ${dot(item.action)}"></div>
                    <div>
                        <strong>${escapeHtml(item.action)}</strong>
                        <span>${date(item.createdAt)} · ${escapeHtml(item.user)}</span>
                        <small>${escapeHtml(details)}</small>
                    </div>
                </article>`;
        }).join("") || '<article><div class="audit-dot audit-blue"></div><div><strong>Nema zabeleženih promena</strong></div></article>';
    }

    // ---- Data ----

    async function load() {
        const data = await request("/api/compliance");
        if (!data || !Array.isArray(data.vehicles)) {
            throw new Error("Server nije vratio ispravne podatke o usklađenosti.");
        }

        state.data = data;
        if (!state.data.vehicles.some(vehicle => vehicle.id === state.selectedId)) {
            const first = state.data.vehicles.find(vehicle => vehicle.status === "blocked") || state.data.vehicles[0];
            state.selectedId = first?.id || null;
        }
        renderSummary();
        renderList();
        renderDetail();
    }

    async function refreshAfterSave(title, message) {
        try {
            await load();
            showToast(title, message);
        } catch (error) {
            showToast("Sačuvano, prikaz nije osvežen", error.message, "warning");
        }
    }

    // ---- Modals ----

    function openModal(modal) {
        modal.classList.add("open");
        modal.setAttribute("aria-hidden", "false");
        document.body.classList.add("pm-modal-open");
    }

    function closeModals() {
        root.ownerDocument.querySelectorAll(".compliance-modal.open").forEach(modal => {
            modal.classList.remove("open");
            modal.setAttribute("aria-hidden", "true");
        });
        document.body.classList.remove("pm-modal-open");
    }

    function openDocument(document = null, type = document?.documentType || "") {
        if (!selected()) return;
        const form = $("documentForm");
        form.reset();
        state.documentId = document?.id || null;
        $("documentType").value = document?.documentType || type;
        $("documentNumber").value = document?.number || "";
        $("documentIssueDate").value = document?.issueDate || "";
        $("documentExpiryDate").value = document?.expiryDate || "";
        $("documentIssuer").value = document?.issuer || "";
        $("documentNote").value = document?.note || "";
        const saveStatus = $("documentSaveStatus");
        saveStatus.hidden = true;
        saveStatus.textContent = "";
        saveStatus.className = "compliance-save-status";
        $("documentModalTitle").textContent = document ? "Izmena dokumenta" : "Novi dokument";
        const submit = form.querySelector('[type="submit"]');
        if (submit) submit.textContent = document ? "Sačuvaj izmene" : "Sačuvaj dokument";
        const content = root.ownerDocument.querySelector(".file-upload-content");
        if (content && content.dataset.original) {
            content.innerHTML = document?.fileId
                ? `<strong>Postojeći dokument je sačuvan</strong><span>Izaberite novi fajl samo ako želite da ga zamenite.</span>`
                : content.dataset.original;
        }
        openModal($("documentModal"));
        window.setTimeout(() => $("documentType").focus(), 50);
    }

    function localNow() {
        const now = new Date();
        return new Date(now.getTime() - now.getTimezoneOffset() * 60000).toISOString().slice(0, 16);
    }

    function openLog(kind, entry = null) {
        if (!selected()) return;
        const config = LOG_FORMS[kind];
        if (!config) return;
        state.logForm = kind;
        state.logEntryId = entry?.id || null;
        $("logForm").reset();
        $("logModalKicker").textContent = config.kicker;
        $("logModalTitle").textContent = entry ? `Izmena: ${config.title.toLowerCase()}` : config.title;
        const submit = $("logForm").querySelector('[type="submit"]');
        if (submit) submit.textContent = entry ? "Sačuvaj izmene" : "Sačuvaj";
        $("logKindField").hidden = !config.kinds;
        $("logSeverityField").hidden = !config.severity;
        $("logCostField").hidden = !config.cost;
        $("logOdometerField").hidden = !config.odometer;
        $("logWorkshopField").hidden = !config.workshop;
        $("logCompletedField").hidden = !config.completed;
        $("logDate").value = entry?.occurredAt ? new Date(new Date(entry.occurredAt).getTime() - new Date(entry.occurredAt).getTimezoneOffset() * 60000).toISOString().slice(0, 16) : localNow();
        $("logTitle").value = entry?.title || "";
        $("logDescription").value = entry?.description || "";
        $("logKind").value = entry?.kind || (config.kinds ? "ServiceMinor" : config.kind);
        $("logSeverity").value = entry?.severity === "Critical" ? "Critical" : "Warning";
        $("logOdometer").value = entry?.odometerKm ?? (config.odometer ? selected().odometerKm ?? "" : "");
        $("logCost").value = entry?.cost ?? "";
        $("logWorkshop").value = entry?.workshop || "";
        $("logCompleted").value = entry?.status === "Open" ? "false" : "true";
        openModal($("logModal"));
        window.setTimeout(() => $("logTitle").focus(), 50);
    }

    async function saveDocument(event) {
        event.preventDefault();
        const vehicle = selected();
        if (!vehicle) return;
        if (!$("documentType").value) { showToast("Nedostaje tip", "Izaberite tip dokumenta.", "warning"); return; }
        if (!$("documentExpiryDate").value) { showToast("Nedostaje datum", "Unesite datum važenja dokumenta.", "warning"); return; }

        const body = new FormData();
        body.append("documentType", $("documentType").value);
        body.append("expiryDate", $("documentExpiryDate").value);
        [["number", "documentNumber"], ["issueDate", "documentIssueDate"], ["issuer", "documentIssuer"], ["note", "documentNote"]].forEach(([key, id]) => {
            const value = $(id).value.trim();
            if (value) body.append(key, value);
        });
        const file = $("documentFile").files[0];
        if (file) body.append("file", file);

        const form = $("documentForm");
        const submit = form.querySelector('[type="submit"]');
        const status = $("documentSaveStatus");
        if (submit?.disabled) return;
        if (submit) {
            submit.disabled = true;
            submit.textContent = "Čuvanje…";
        }
        status.hidden = false;
        status.className = "compliance-save-status";
        status.textContent = "Čuvanje dokumenta…";
        try {
            const editing = Boolean(state.documentId);
            const url = `/api/compliance/vehicles/${vehicle.id}/documents${editing ? `/${state.documentId}` : ""}`;
            await request(url, { method: editing ? "PUT" : "POST", body });
            closeModals();
            state.documentId = null;
            await refreshAfterSave(editing ? "Dokument ažuriran" : "Dokument sačuvan", `${vehicle.registration}: izmene su evidentirane.`);
        } catch (error) {
            status.className = "compliance-save-status compliance-save-status-error";
            status.textContent = error.message || "Čuvanje dokumenta nije uspelo. Pokušajte ponovo.";
            showToast("Čuvanje nije uspelo", status.textContent, "danger");
        } finally {
            if (submit) {
                submit.disabled = false;
                submit.textContent = state.documentId ? "Sačuvaj izmene" : "Sačuvaj dokument";
            }
        }
    }

    async function saveLog(event) {
        event.preventDefault();
        const vehicle = selected();
        const config = LOG_FORMS[state.logForm];
        if (!vehicle || !config) return;
        const title = $("logTitle").value.trim();
        if (!title) { showToast("Nedostaje naslov", "Unesite naslov.", "warning"); return; }

        const number = id => $(id).value === "" ? null : Number($(id).value);
        const payload = {
            kind: config.kinds ? $("logKind").value : config.kind,
            title,
            description: $("logDescription").value.trim() || null,
            occurredAt: $("logDate").value ? new Date($("logDate").value).toISOString() : null,
            odometerKm: config.odometer ? number("logOdometer") : null,
            cost: config.cost ? number("logCost") : null,
            severity: config.severity ? $("logSeverity").value : null,
            workshop: config.workshop ? ($("logWorkshop").value.trim() || null) : null,
            completed: config.completed ? $("logCompleted").value === "true" : true
        };

        const submit = $("logForm").querySelector('[type="submit"]');
        if (submit?.disabled) return;
        if (submit) submit.disabled = true;
        try {
            const editing = Boolean(state.logEntryId);
            const url = `/api/compliance/vehicles/${vehicle.id}/log${editing ? `/${state.logEntryId}` : ""}`;
            await request(url, { method: editing ? "PUT" : "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(payload) });
            closeModals();
            state.logEntryId = null;
            await refreshAfterSave(editing ? "Izmena sačuvana" : "Unos sačuvan", `${config.title}: ${vehicle.registration}.`);
        } catch (error) {
            showToast("Greška", error.message, "danger");
        } finally {
            if (submit) submit.disabled = false;
        }
    }

    async function saveTrailer(event) {
        event.preventDefault();
        const vehicle = selected();
        if (!vehicle) return;
        try {
            await request(`/api/compliance/vehicles/${vehicle.id}/trailer`, {
                method: "POST",
                headers: { "Content-Type": "application/json" },
                body: JSON.stringify({ trailerId: $("trailerSelect").value || null })
            });
            closeModals();
            await refreshAfterSave("Prikolica promenjena", vehicle.registration);
        } catch (error) {
            showToast("Greška", error.message, "danger");
        }
    }

    async function resolve(id) {
        try {
            await request(`/api/compliance/log/${id}/resolve`, { method: "POST" });
            await refreshAfterSave("Rešeno", "Zapis je označen kao završen.");
        } catch (error) {
            showToast("Greška", error.message, "danger");
        }
    }

    // ---- Events ----

    root.querySelectorAll("[data-status-filter]").forEach(button => {
        button.addEventListener("click", () => {
            root.querySelectorAll("[data-status-filter]").forEach(item => {
                item.classList.toggle("active", item === button);
                item.setAttribute("aria-pressed", String(item === button));
            });
            state.status = button.dataset.statusFilter;
            renderList();
        });
    });

    $("vehicleSearch").addEventListener("input", renderList);
    $("vehicleTypeFilter").addEventListener("change", renderList);

    function selectVehicle(card) {
        if (!card) return;
        state.selectedId = card.dataset.vehicleId;
        renderDetail();
        if (window.matchMedia("(max-width: 1100px)").matches) $("vehicleDetailPanel").scrollIntoView({ behavior: "smooth", block: "start" });
    }

    $("vehicleList").addEventListener("click", event => {
        if (event.target.closest("button, a")) return;
        selectVehicle(event.target.closest("[data-vehicle-id]"));
    });
    $("vehicleList").addEventListener("keydown", event => {
        if ((event.key === "Enter" || event.key === " ") && event.target.matches("[data-vehicle-id]")) {
            event.preventDefault();
            selectVehicle(event.target);
        }
    });

    root.querySelectorAll(".detail-tab").forEach(tab => {
        tab.addEventListener("click", () => {
            root.querySelectorAll(".detail-tab").forEach(item => {
                item.classList.toggle("active", item === tab);
                item.setAttribute("aria-selected", String(item === tab));
                item.tabIndex = item === tab ? 0 : -1;
            });
            root.querySelectorAll(".detail-tab-content").forEach(content => content.classList.toggle("active", content.dataset.content === tab.dataset.tab));
        });
    });

    $("showBlockedVehicles")?.addEventListener("click", () => root.querySelector('[data-status-filter="blocked"]')?.click());
    $("refreshCompliance")?.addEventListener("click", async () => {
        const button = $("refreshCompliance");
        button.disabled = true;
        try {
            await load();
            showToast("Osveženo", "Podaci su ponovo učitani.", "info");
        } catch (error) {
            showToast("Osvežavanje nije uspelo", error.message, "danger");
        } finally {
            button.disabled = false;
        }
    });
    $("addDocumentTop")?.addEventListener("click", () => openDocument());
    $("addDocument")?.addEventListener("click", () => openDocument());
    function openRequirement(type) {
        const vehicle = selected();
        const requirement = vehicle?.requirements.find(item => item.type === type);
        const document = vehicle?.documents.find(item => item.id === requirement?.documentId)
            || vehicle?.documents.find(item => item.documentType === type);
        openDocument(document || null, type);
    }

    $("repairCompliance")?.addEventListener("click", () => {
        const issue = selected()?.requirements.find(item => item.state === "missing" || item.state === "expired");
        if (issue) openRequirement(issue.type);
    });
    $("complianceIssueList").addEventListener("click", event => {
        const button = event.target.closest("[data-requirement-type]");
        if (button) openRequirement(button.dataset.requirementType);
    });
    $("documentList").addEventListener("click", event => {
        const button = event.target.closest("[data-document-id], [data-document]");
        if (!button) return;
        if (button.dataset.documentId) {
            const document = selected()?.documents.find(item => item.id === button.dataset.documentId);
            if (document) openDocument(document);
        } else {
            const document = selected()?.documents.find(item => item.documentType === button.dataset.document);
            openDocument(document || null);
        }
    });
    $("addService")?.addEventListener("click", () => openLog("service"));
    $("addRepair")?.addEventListener("click", () => openLog("repair"));
    $("addFault")?.addEventListener("click", () => openLog("fault"));
    $("addNote")?.addEventListener("click", () => openLog("note"));
    $("changeTrailer")?.addEventListener("click", () => {
        $("trailerSelect").value = selected()?.trailer?.id || "";
        openModal($("trailerModal"));
    });
    root.ownerDocument.addEventListener("click", event => {
        const resolveButton = event.target.closest("[data-resolve]");
        if (resolveButton) resolve(resolveButton.dataset.resolve);
        const editButton = event.target.closest("[data-edit-log]");
        if (editButton) {
            const vehicle = selected();
            const entry = vehicle && [...vehicle.service, ...vehicle.repairs, ...vehicle.faults, ...vehicle.notes].find(item => item.id === editButton.dataset.editLog);
            if (entry) openLog(entry.kind === "ServiceMinor" || entry.kind === "ServiceMajor" ? "service" : entry.kind.toLowerCase(), entry);
        }
        if (event.target.closest("[data-close-modal]")) closeModals();
    });
    document.addEventListener("keydown", event => { if (event.key === "Escape") closeModals(); });

    $("documentForm").addEventListener("submit", saveDocument);
    $("logForm").addEventListener("submit", saveLog);
    $("trailerForm").addEventListener("submit", saveTrailer);

    const fileInput = $("documentFile");
    const fileContent = root.ownerDocument.querySelector(".file-upload-content");
    if (fileContent) fileContent.dataset.original = fileContent.innerHTML;
    fileInput?.addEventListener("change", () => {
        const file = fileInput.files && fileInput.files[0];
        if (file && fileContent) {
            fileContent.innerHTML = `<strong>${escapeHtml(file.name)}</strong><span>${Math.round(file.size / 1024)} KB · spremno za upload</span>`;
        }
    });

    load().catch(error => {
        $("vehicleList").innerHTML = `<div class="compliance-empty-state" role="alert"><strong>Podaci nisu učitani</strong><span>${escapeHtml(error.message)}</span><button type="button" class="pm-btn pm-btn-secondary" id="retryCompliance">Pokušaj ponovo</button></div>`;
        $("retryCompliance")?.addEventListener("click", () => load().catch(retryError => showToast("Greška", retryError.message, "danger")));
        showToast("Učitavanje nije uspelo", error.message, "danger");
    });
})();
