// "Kalkulacija ture" (W6): place search for From / To, the truck route from /api/routing/route,
// then api/business/trip-calculation for the costs; the answer is drawn as a table.
(function () {
    "use strict";

    const $ = id => document.getElementById(id);
    const root = document.querySelector('[data-module="trip-calculation"]');
    const money = value => `${new Intl.NumberFormat("sr-Latn-RS", { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(value)} €`;
    const number = (value, digits = 0) => new Intl.NumberFormat("sr-Latn-RS", { maximumFractionDigits: digits }).format(value);
    const hours = h => `${Math.floor(h)} h ${String(Math.round((h % 1) * 60)).padStart(2, "0")} min`;
    const dateTime = value => new Intl.DateTimeFormat("sr-Latn-RS", { dateStyle: "short", timeStyle: "short" }).format(new Date(value));
    const optional = id => { const v = $(id)?.value.trim(); return v === "" || v === undefined ? null : Number(v); };

    function el(tag, className, text) {
        const node = document.createElement(tag);
        if (className) node.className = className;
        if (text !== undefined) node.textContent = text;
        return node;
    }

    function bindPlace(box) {
        const input = box.querySelector("input.pm-input");
        const lat = box.querySelector("[data-lat]");
        const lon = box.querySelector("[data-lon]");
        const results = box.querySelector("[data-results]");
        let timer = 0;
        let last = "";
        const hide = () => { results.hidden = true; results.replaceChildren(); };

        input.addEventListener("input", () => {
            lat.value = ""; lon.value = "";
            window.clearTimeout(timer);
            const query = input.value.trim();
            if (query.length < 2) { hide(); return; }
            timer = window.setTimeout(async () => {
                last = query;
                try {
                    const response = await fetch(`/api/geocode?q=${encodeURIComponent(query)}&limit=6`, { headers: { Accept: "application/json" }, credentials: "same-origin" });
                    const places = response.ok ? await response.json() : [];
                    if (query !== last) return;
                    results.replaceChildren(...(places.length ? places.map(place => {
                        const option = el("button", "pm-stop-search-option", place.displayName);
                        option.type = "button";
                        option.addEventListener("click", () => {
                            input.value = place.displayName;
                            lat.value = place.lat; lon.value = place.lon;
                            hide();
                        });
                        return option;
                    }) : [el("div", "pm-help pm-stop-search-empty", "Nema rezultata.")]));
                    results.hidden = false;
                } catch { hide(); }
            }, 300);
        });
        input.addEventListener("keydown", event => { if (event.key === "Escape") hide(); });
        input.addEventListener("blur", () => window.setTimeout(hide, 200));
    }

    function point(key) {
        const box = document.querySelector(`[data-place="${key}"]`);
        const lat = Number(box.querySelector("[data-lat]").value);
        const lon = Number(box.querySelector("[data-lon]").value);
        return box.querySelector("[data-lat]").value && Number.isFinite(lat) && Number.isFinite(lon) ? { latitude: lat, longitude: lon } : null;
    }

    // Outside the server's road network: the straight line (x 1.25 for the roads) at 65 km/h,
    // the countries along it; or the km and hours typed by hand.
    function estimate(from, to) {
        const rad = d => d * Math.PI / 180;
        const dLat = rad(to.latitude - from.latitude);
        const dLon = rad(to.longitude - from.longitude);
        const a = Math.sin(dLat / 2) ** 2 + Math.cos(rad(from.latitude)) * Math.cos(rad(to.latitude)) * Math.sin(dLon / 2) ** 2;
        const straight = 6371000 * 2 * Math.atan2(Math.sqrt(a), Math.sqrt(1 - a));
        const coordinates = [];
        for (let i = 0; i <= 400; i++) {
            const t = i / 400;
            coordinates.push([from.longitude + (to.longitude - from.longitude) * t, from.latitude + (to.latitude - from.latitude) * t]);
        }
        const distance = straight * 1.25;
        return { geometry: { coordinates }, distance, duration: distance / (65 / 3.6), estimated: true };
    }

    function withManual(route) {
        const km = optional("manualKm");
        const h = optional("manualHours");
        if (km === null && h === null) return route;
        const distance = km !== null ? km * 1000 : route.distance;
        const duration = h !== null ? h * 3600 : route.duration * (distance / route.distance);
        return { ...route, distance, duration, manual: true };
    }

    function truck() {
        const option = $("vehicle").selectedOptions[0];
        if (!option?.value) return { grossWeightT: 40, heightM: 4, widthM: 2.55, lengthM: 16.5, axleLoadT: 11.5, axles: 5 };
        const d = option.dataset;
        return { grossWeightT: Number(d.weight), heightM: Number(d.height), widthM: Number(d.width), lengthM: Number(d.length), axleLoadT: Number(d.axle), axles: Number(d.axles) };
    }

    function show(summary, nodes) {
        $("calcSummary").textContent = summary;
        $("calcBody").replaceChildren(...nodes);
    }

    function render(route, response, bans) {
        const c = response.calculation;
        const nodes = [];

        const facts = el("div", "pm-calc-facts");
        [
            ["Ruta", `${number(c.distanceKm)} km`],
            ["Vožnja", hours(c.drivingHours)],
            ["Dani vozača", String(c.days)],
            ["Ukupno vreme", `${number(c.totalHours, 1)} h`],
            ["Gorivo", `${number(c.fuelLiters)} L (${number(response.consumptionLPer100Km, 1)} L/100 km, ${response.consumptionSource})`],
            ["Po državama", Object.entries(response.countryKm).map(([k, v]) => `${k} ${number(v)} km`).join(" · ")],
            ["Polazak", response.departureAt ? dateTime(response.departureAt) : "nije uneto"],
            ["Dolazak (procena)", response.arrivalAt ? dateTime(response.arrivalAt) : "nije uneto"],
        ].forEach(([label, value], index, all) => {
            const item = el("div", index >= all.length - 2 ? "pm-calc-fact is-wide" : "pm-calc-fact");
            item.append(el("span", "pm-label", label), el("strong", "", value));
            facts.append(item);
        });
        nodes.push(facts);

        const table = el("table", "pm-table pm-calc-table");
        const body = el("tbody");
        c.lines.forEach(line => {
            const row = el("tr");
            row.append(el("td", "", line.label), el("td", "pm-help", line.detail || ""), el("td", "pm-calc-amount", money(line.amount)));
            body.append(row);
        });
        const total = el("tr", "pm-calc-total");
        total.append(el("td", "", "Ukupni procenjeni troškovi"), el("td", "pm-help", `${number(c.costPerKm, 3)} €/km`), el("td", "pm-calc-amount", money(c.totalCost)));
        body.append(total);
        const suggested = el("tr");
        suggested.append(el("td", "", "Predložena cena"), el("td", "pm-help", `troškovi + ${$("margin").value || 0} %`), el("td", "pm-calc-amount", money(c.suggestedPrice)));
        body.append(suggested);
        table.append(body);
        nodes.push(table);

        if (!response.departureAt) {
            nodes.push(el("p", "pm-help", "Polazak nije unet: dolazak i zabrane vožnje nisu provereni. Upišite datum ili ga unesite u nalogu."));
        }

        if (response.pendingCostId) {
            const pending = el("p", "pm-help", `Od toga na čekanju: ${(response.pendingCosts || []).map(item => `${number(item.amount, 2)} ${item.currency}`).join(" · ")}. `);
            const review = el("a", "", "Otvori proveru troška");
            review.href = `/moderation?cost=${encodeURIComponent(response.pendingCostId)}#cost-${encodeURIComponent(response.pendingCostId)}`;
            pending.append(review);
            nodes.push(pending);
        }

        if (c.profit !== null && c.profit !== undefined) {
            const good = c.profit >= 0;
            const verdict = el("div", `pm-calc-verdict ${good ? "is-good" : "is-bad"}`);
            verdict.append(
                el("strong", "", good ? `Zarada ${money(c.profit)}` : `Gubitak ${money(-c.profit)}`),
                el("span", "", ` · marža ${number(c.marginPercent, 1)} % · ${number(c.pricePerKm, 2)} €/km`));
            nodes.push(verdict);
        }

        if (bans.length) {
            const list = el("ul", "pm-calc-bans");
            bans.forEach(ban => list.append(el("li", "", ban.text)));
            nodes.push(el("h3", "pm-vehicle-detail-subheading", "Zabrane vožnje na ruti"), list);
        }

        const how = route.manual ? " · km/sati uneti ručno" : route.estimated ? " · PROCENA: relacija je van serverske mreže (vazdušna linija × 1,25, 65 km/h)" : "";
        show(`${number(c.distanceKm)} km · ${hours(c.drivingHours)} vožnje · troškovi ${money(c.totalCost)}${how}`, nodes);
    }

    async function calculate(event) {
        event.preventDefault();
        const from = point("from");
        const to = point("to");
        if (!from || !to) { show("Izaberite mesto utovara i istovara iz ponuđenih rezultata.", []); return; }

        const button = $("calcButton");
        button.disabled = true;
        show("Računam rutu…", []);
        try {
            const departure = $("departure").value ? new Date($("departure").value).toISOString() : null;
            const routeResponse = await fetch("/api/routing/route", {
                method: "POST", credentials: "same-origin",
                headers: { "Content-Type": "application/json", Accept: "application/json" },
                body: JSON.stringify({ start: from, destination: to, profile: "truck", avoidRestricted: true, truck: truck(), departureAt: departure }),
            });
            const routing = await routeResponse.json().catch(() => ({}));
            let route = routing.routes?.[routing.selectedRouteIndex || 0];
            if (!routeResponse.ok || !route || routing.code !== "Ok") {
                if (routing.code !== "OutOfCoverage" && optional("manualKm") === null) {
                    show(routing.message || "Ruta nije pronađena.", []);
                    return;
                }
                route = estimate(from, to);
            }
            route = withManual(route);

            const calcResponse = await fetch("/api/business/trip-calculation", {
                method: "POST", credentials: "same-origin",
                headers: { "Content-Type": "application/json", Accept: "application/json" },
                body: JSON.stringify({
                    coordinates: route.geometry?.coordinates || [],
                    distanceMeters: route.distance,
                    durationSeconds: route.duration,
                    vehicleId: $("vehicle").value || null,
                    orderId: root?.dataset.orderId || null,
                    consumptionLPer100Km: optional("consumption"),
                    fuelPricePerLiter: optional("fuelPrice"),
                    driverCostPerDay: optional("driverCost"),
                    otherWorkHours: optional("workHours"),
                    otherCosts: optional("otherCosts"),
                    price: optional("price"),
                    targetMarginPercent: optional("margin"),
                    emptyReturnKm: optional("emptyKm"),
                }),
            });
            const result = await calcResponse.json().catch(() => ({}));
            if (!calcResponse.ok) { show(result.message || "Kalkulacija nije uspela.", []); return; }
            render(route, result, routing.bans || []);
        } catch {
            show("Server nije dostupan. Pokušajte ponovo.", []);
        } finally {
            button.disabled = false;
        }
    }

    function bind() {
        const form = $("calcForm");
        if (!form) return;
        document.querySelectorAll("[data-place]").forEach(bindPlace);
        form.addEventListener("submit", calculate);
        if (point("from") && point("to")) form.requestSubmit();
    }

    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", bind, { once: true });
    else bind();
})();
