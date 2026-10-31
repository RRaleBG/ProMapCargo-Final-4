(() => {
    "use strict";

    const root = document.getElementById("driverDetailsPage");
    if (!root) return;

    const pathParts = window.location.pathname.split("/").filter(Boolean);
    const driverId = pathParts[pathParts.length - 1];
    const http = window.ProMapCargo?.http;
    const detailUrl = `/api/business/drivers/${encodeURIComponent(driverId)}/details`;

    function escapeHtml(value) {
        return String(value == null ? "" : value)
            .replace(/&/g, "&amp;")
            .replace(/</g, "&lt;")
            .replace(/>/g, "&gt;")
            .replace(/\"/g, "&quot;")
            .replace(/'/g, "&#039;");
    }

    function formatDate(value) {
        if (!value) return "—";
        const date = new Date(value);
        if (Number.isNaN(date.getTime())) return "—";
        return new Intl.DateTimeFormat("sr-Latn-RS", { dateStyle: "short", timeStyle: "short" }).format(date);
    }

    function formatMoney(value, currency) {
        const amount = Number(value || 0);
        return `${new Intl.NumberFormat("sr-Latn-RS", { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(amount)} ${currency || "EUR"}`;
    }

    function getInitials(name) {
        const parts = String(name || "?").trim().split(/\s+/).filter(Boolean);
        if (!parts.length) return "?";
        if (parts.length === 1) return parts[0].substring(0, 2).toUpperCase();
        return (parts[0].substring(0, 1) + parts[parts.length - 1].substring(0, 1)).toUpperCase();
    }

    function setText(id, value) {
        const element = document.getElementById(id);
        if (element) element.textContent = value || "—";
    }

    function setLink(id, href, enabled) {
        const element = document.getElementById(id);
        if (!element) return;
        element.setAttribute("href", href || "#");
        element.setAttribute("aria-disabled", enabled ? "false" : "true");
        element.classList.toggle("pm-btn-disabled", !enabled);
    }

    function day(value) {
        if (!value) return "—";
        const date = new Date(`${value}T00:00:00`);
        const today = new Date(new Date().toDateString());
        const days = Math.round((date - today) / 86400000);
        return date.toLocaleDateString("sr-Latn-RS") + (days < 0 ? " · ISTEKLO" : days <= 30 ? ` · ističe za ${days} d` : "");
    }

    function renderTrips(details) {
        const container = document.getElementById("driverTripDetails");
        if (!container) return;
        const trips = details && Array.isArray(details.trips) ? details.trips : [];
        if (!trips.length) {
            container.innerHTML = '<div class="pm-driver-detail-value">Vozač nema evidentiranih tura.</div>';
            return;
        }

        container.innerHTML = trips.map(function (trip) {
            const costs = Array.isArray(trip.costs) ? trip.costs : [];
            const costHtml = costs.length
                ? '<ul class="pm-driver-trip-cost-list">' + costs.map(function (cost) {
                    const receiptLink = cost.receiptFileId
                        ? ` <a class="pm-btn pm-btn-sm" href="/api/files/${encodeURIComponent(cost.receiptFileId)}" target="_blank" rel="noopener">Račun</a>`
                        : "";
                    return '<li><strong>' + escapeHtml(cost.category || 'Trošak') + '</strong> · ' +
                        escapeHtml(formatMoney(cost.amount, cost.currency || trip.currency)) +
                        ' · ' + escapeHtml(cost.paymentMethod || '—') +
                        (cost.location ? ' · ' + escapeHtml(cost.location) : '') + receiptLink + '</li>';
                }).join('') + '</ul>'
                : '<div class="pm-driver-detail-value">Nema unetih troškova za ovu turu.</div>';

            return '<article class="pm-driver-trip-card">' +
                '<div class="pm-driver-trip-card-head">' +
                    '<div><strong>' + escapeHtml(trip.tripNumber || 'Tura') + '</strong><div class="pm-driver-detail-label">' + escapeHtml(trip.route || 'Ruta nije definisana') + '</div></div>' +
                    '<a class="pm-btn pm-btn-sm" href="/trips/details/' + encodeURIComponent(trip.id) + '">Detalji ture</a>' +
                '</div>' +
                '<div class="pm-driver-detail-grid">' +
                    '<div class="pm-driver-detail-item"><div class="pm-driver-detail-label">Nalog</div><div class="pm-driver-detail-value">' + escapeHtml(trip.orderNumber || '—') + '</div></div>' +
                    '<div class="pm-driver-detail-item"><div class="pm-driver-detail-label">Kupac</div><div class="pm-driver-detail-value">' + escapeHtml(trip.customerName || '—') + '</div></div>' +
                    '<div class="pm-driver-detail-item"><div class="pm-driver-detail-label">Status</div><div class="pm-driver-detail-value">' + escapeHtml(trip.status || '—') + ' · ' + escapeHtml(trip.executionState || '—') + '</div></div>' +
                    '<div class="pm-driver-detail-item"><div class="pm-driver-detail-label">Napredak</div><div class="pm-driver-detail-value">' + escapeHtml(Math.round(Number(trip.routeProgressPercent || 0)) + '%') + '</div></div>' +
                    '<div class="pm-driver-detail-item"><div class="pm-driver-detail-label">Polazak</div><div class="pm-driver-detail-value">' + escapeHtml(formatDate(trip.startedAt || trip.plannedStartAt)) + '</div></div>' +
                    '<div class="pm-driver-detail-item"><div class="pm-driver-detail-label">Trošak</div><div class="pm-driver-detail-value">' + escapeHtml(formatMoney(trip.spentAmount || 0, trip.currency)) + ' · Na čekanju ' + escapeHtml(formatMoney(trip.pendingAmount || 0, trip.currency)) + '</div></div>' +
                '</div>' +
                '<div class="pm-driver-detail-label">Troškovi ture</div>' + costHtml +
            '</article>';
        }).join('');
    }

    function fill(details) {
        document.getElementById("detailAvatar").textContent = getInitials(details.fullName);
        setText("detailName", details.fullName || "Bez imena");
        setText("detailLicense", details.licenseNumber ? `Vozačka licenca · ${details.licenseNumber}` : "Vozačka licenca nije uneta");
        setText("detailLicenseValue", details.licenseNumber || "Nije uneto");
        setText("detailPhone", details.phone || "Nije uneto");
        setText("detailCountry", details.currentCountryCode || "—");
        setText("detailGps", formatDate(details.lastGpsAt));
        setText("detailEmployee", details.employeeNumber);
        setText("detailEmail", details.email);
        setText("detailCategories", details.licenseCategories);
        setText("detailLicenseExpiry", day(details.licenseExpiry));
        setText("detailCode95", day(details.code95Expiry));
        setText("detailAdr", day(details.adrExpiry));
        setText("detailTachoCard", details.tachographCardNumber ? `${details.tachographCardNumber} · ${day(details.tachographCardExpiry)}` : "—");
        setText("detailMedical", day(details.medicalExpiry));
        setText("detailHired", details.hireDate ? new Date(`${details.hireDate}T00:00:00`).toLocaleDateString("sr-Latn-RS") : "—");
        setText("detailAddress", details.address);
        setText("detailNotes", details.notes);
        setText("detailVehicle", details.vehicle ? [details.vehicle.registration, details.vehicle.make, details.vehicle.model].filter(Boolean).join(" · ") : "Nije dodeljeno");
        setText("detailTrip", details.trips && details.trips.length ? (details.trips[0].tripNumber || "Tura") : "Nema aktivne ture");
        setText("detailGpsStatus", details.lastGpsAt ? "Online / istorija dostupna" : "Offline");
        const statusEl = document.getElementById("detailStatus");
        if (statusEl) {
            statusEl.innerHTML = `<span class="pm-driver-status"><span class="pm-driver-status-dot"></span>${escapeHtml(details.status || "Nepoznato")}</span>`;
        }

        setLink("detailVehicleLink", details.vehicle?.id ? `/vehicles/details/${encodeURIComponent(details.vehicle.id)}` : "/vehicles", Boolean(details.vehicle?.id));
        setLink("detailTripLink", details.trips && details.trips.length ? `/trips/details/${encodeURIComponent(details.trips[0].id)}` : "/trips", Boolean(details.trips && details.trips.length));
        renderTrips(details);
    }

    async function load() {
        if (!driverId || !http?.get) {
            throw new Error("Detalji vozača trenutno nisu dostupni.");
        }

        const seeded = window.ProMapCargo?.initialData?.take?.(detailUrl);
        const details = seeded !== undefined ? seeded : await http.get(detailUrl);
        if (!details) {
            throw new Error("Detalji vozača trenutno nisu dostupni.");
        }

        fill(details);
    }

    // ---- EES / Schengen 90-180 days ----
    const eesUrl = `/api/ees/drivers/${encodeURIComponent(driverId)}`;
    const EES_LEVEL = {
        ok: { label: "U redu", css: "ok" },
        warning: { label: "Pažnja", css: "warning" },
        critical: { label: "Kritično", css: "critical" },
        overstay: { label: "Prekoračenje", css: "critical" },
    };

    function dateOnly(value) {
        return value ? new Date(`${value}T00:00:00`).toLocaleDateString("sr-Latn-RS") : "—";
    }

    function renderEes(report) {
        const summary = document.getElementById("eesSummary");
        const periods = document.getElementById("eesPeriods");
        const stays = document.getElementById("eesStays");
        if (!summary || !report) return;

        const s = report.status;
        const level = EES_LEVEL[String(s.level).toLowerCase()] || EES_LEVEL.ok;
        summary.innerHTML = `
            <div class="pm-ees-gauge pm-ees-${level.css}" style="--ees-used:${Math.min(100, Math.round(s.usedDays * 100 / 90))}%">
                <strong>${s.usedDays}</strong><span>/ 90 dana</span>
            </div>
            <div class="pm-driver-detail-grid">
                <div class="pm-driver-detail-item"><div class="pm-driver-detail-label">Preostalo</div><div class="pm-driver-detail-value">${s.remainingDays} dana · skor ${s.score}/100</div></div>
                <div class="pm-driver-detail-item"><div class="pm-driver-detail-label">Stanje</div><div class="pm-driver-detail-value"><span class="pm-ees-badge pm-ees-${level.css}">${level.label}</span> ${s.inSchengenNow ? "· sada u Šengenu" : "· van Šengena"}</div></div>
                <div class="pm-driver-detail-item"><div class="pm-driver-detail-label">Može da ostane do</div><div class="pm-driver-detail-value">${s.canStayUntil ? dateOnly(s.canStayUntil) : "Ne sme da uđe"}</div></div>
                <div class="pm-driver-detail-item"><div class="pm-driver-detail-label">Sledeći ulazak moguć</div><div class="pm-driver-detail-value">${s.nextEntryPossibleOn ? dateOnly(s.nextEntryPossibleOn) : "Odmah"}</div></div>
                <div class="pm-driver-detail-item"><div class="pm-driver-detail-label">Period računanja</div><div class="pm-driver-detail-value">${dateOnly(s.windowStart)} – ${dateOnly(s.today)}</div></div>
                <div class="pm-driver-detail-item"><div class="pm-driver-detail-label">Oslobađa se u 30 dana</div><div class="pm-driver-detail-value">${s.freesUp.length} dana</div></div>
            </div>`;

        periods.innerHTML = s.periods.length
            ? `<div class="pm-driver-detail-label">Boravci u Šengenu (poslednjih 180 dana)</div><ul class="pm-ees-list">${s.periods.slice().reverse().map(p =>
                `<li>${dateOnly(p.from)} – ${dateOnly(p.to)} <strong>${p.days} d</strong></li>`).join("")}</ul>`
            : '<div class="pm-driver-detail-value">Nema dana u Šengenu u poslednjih 180 dana.</div>';

        stays.innerHTML = report.manualStays.length
            ? `<div class="pm-driver-detail-label">Ručno uneti boravci</div><ul class="pm-ees-list">${report.manualStays.map(m =>
                `<li>${dateOnly(m.enteredOn)} – ${m.exitedOn ? dateOnly(m.exitedOn) : "i dalje"} ${m.note ? "· " + escapeHtml(m.note) : ""}
                 <button type="button" class="pm-btn pm-btn-sm" data-ees-delete="${escapeHtml(m.id)}">Obriši</button></li>`).join("")}</ul>`
            : "";
    }

    async function loadEes() {
        const seeded = window.ProMapCargo?.initialData?.take?.(eesUrl);
        renderEes(seeded !== undefined ? seeded : await http.get(eesUrl));
    }

    document.getElementById("eesStayForm")?.addEventListener("submit", async function (event) {
        event.preventDefault();
        const form = new FormData(event.currentTarget);
        try {
            await http.post(`${eesUrl}/stays`, {
                enteredOn: form.get("enteredOn"),
                exitedOn: form.get("exitedOn") || null,
                note: form.get("note") || null,
            });
            event.currentTarget.reset();
            renderEes(await http.get(eesUrl));
        } catch (error) {
            window.ProMapCargo?.toast?.error(error?.message || "Boravak nije sačuvan.");
        }
    });

    document.getElementById("eesStays")?.addEventListener("click", async function (event) {
        const id = event.target?.closest?.("[data-ees-delete]")?.dataset.eesDelete;
        if (!id || !confirm("Obrisati ovaj boravak?")) return;
        await http.delete(`/api/ees/stays/${encodeURIComponent(id)}`);
        renderEes(await http.get(eesUrl));
    });

    loadEes().catch(function () {
        const summary = document.getElementById("eesSummary");
        if (summary) summary.innerHTML = '<div class="pm-driver-detail-value">EES podaci trenutno nisu dostupni.</div>';
    });

    load().catch(function (loadError) {
        const container = document.getElementById("driverTripDetails");
        if (container) {
            container.innerHTML = `<div class="pm-driver-detail-value">${escapeHtml(loadError?.message || "Detalji vozača trenutno nisu dostupni.")}</div>`;
        }
    });
})();
