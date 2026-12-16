(() => {
    "use strict";

    const root = window.ProMapCargo = window.ProMapCargo || {};

    const state = {
        initialized: false,
        activeTab: "basic",
        // Route tab: loading | middle | unloading.
        stopTab: "loading",
        stopIndex: 0,
        stopTypes: [
            ["Loading", "Utovar"],
            ["Unloading", "Istovar"],
            ["LoadingAndUnloading", "Utovar + istovar"],
            ["Border", "Granica"],
            ["Rest", "Odmor"],
            ["Fuel", "Gorivo"],
            ["Other", "Ostalo"]
        ]
    };

    const tabs = ["basic", "cargo", "stops", "review"];
    const $ = id => document.getElementById(id);

    function toast(type, message) {
        const service = root.toast;
        if (service?.[type]) {
            service[type](message);
        }
    }

    function validation() {
        return root.validation;
    }

    function setFieldError(input, message) {
        validation()?.setFieldError(input, message);
    }

    function clearErrors() {
        document.querySelectorAll("#orderForm input, #orderForm select, #orderForm textarea")
            .forEach(input => setFieldError(input, ""));
    }

    function setActiveTab(tabName) {
        if (!tabs.includes(tabName)) {
            tabName = "basic";
        }

        state.activeTab = tabName;

        document.querySelectorAll("[data-order-tab]").forEach(tab => {
            const active = tab.dataset.orderTab === tabName;
            tab.classList.toggle("is-active", active);
            tab.setAttribute("aria-selected", String(active));
            tab.tabIndex = active ? 0 : -1;
        });

        document.querySelectorAll("[data-order-panel]").forEach(panel => {
            const active = panel.dataset.orderPanel === tabName;
            panel.hidden = !active;
            panel.classList.toggle("is-active", active);
        });

        const step = tabs.indexOf(tabName) + 1;
        const status = $("orderStepStatus");
        if (status) {
            status.textContent = `Korak ${step} od ${tabs.length}`;
        }

        if (tabName === "review") {
            updateReview();
        }
    }

    function validateBasic(showToast = true) {
        let valid = true;
        const orderNumber = $("orderNumber");
        const customerName = $("customerName");

        if (!validation()?.required(orderNumber?.value)) {
            setFieldError(orderNumber, "Broj naloga je obavezan.");
            valid = false;
        }

        if (!validation()?.required(customerName?.value)) {
            setFieldError(customerName, "Klijent je obavezan.");
            valid = false;
        }

        [
            [$("transportPrice"), "Cena ne može biti negativna.", 0, Infinity],
            [$("driverEarningPercent"), "Zarada vozača mora biti između 0 i 100 %.", 0, 100],
            [$("advanceAmountEur"), "Akontacija ne može biti negativna.", 0, Infinity],
            [$("advanceAmountRsd"), "Akontacija ne može biti negativna.", 0, Infinity]
        ].forEach(([input, message, min, max]) => {
            if (!input?.value.trim()) {
                return;
            }

            const value = Number(input.value);
            if (!Number.isFinite(value) || value < min || value > max) {
                setFieldError(input, message);
                valid = false;
            }
        });

        if (!valid && showToast) {
            setActiveTab("basic");
            toast("warning", "Popunite obavezna polja u osnovnim podacima.");
        }

        return valid;
    }

    function validateCargo(showToast = true) {
        let valid = true;

        [
            [$("cargoWeightTons"), "Težina ne može biti negativna."],
            [$("cargoVolumeM3"), "Zapremina ne može biti negativna."],
            [$("pallets"), "Broj paleta ne može biti negativan."]
        ].forEach(([input, message]) => {
            if (!input?.value.trim()) {
                return;
            }

            const value = Number(input.value);
            if (!Number.isFinite(value) || value < 0) {
                setFieldError(input, message);
                valid = false;
            }
        });

        if (!valid && showToast) {
            setActiveTab("cargo");
            toast("warning", "Proverite podatke o teretu.");
        }

        return valid;
    }

    function getStopCards() {
        return [...document.querySelectorAll("[data-stop-card]")];
    }

    function stopValue(card, field) {
        return card.querySelector(`[data-stop-field="${field}"]`)?.value.trim() ?? "";
    }

    function readStop(card) {
        const planned = stopValue(card, "planned");

        return {
            type: stopValue(card, "type") || "Other",
            name: stopValue(card, "name"),
            address: stopValue(card, "address"),
            city: stopValue(card, "city"),
            countryCode: stopValue(card, "country").toUpperCase() || null,
            latitude: Number(stopValue(card, "latitude")),
            longitude: Number(stopValue(card, "longitude")),
            plannedAt: planned ? new Date(planned).toISOString() : null,
            serviceMinutes: Number(stopValue(card, "service") || 0),
            notes: stopValue(card, "notes")
        };
    }

    // ---- Route tabs: Utovar | Dodaj tačku | Istovar ----
    // Saved in that order, so the route (and the driver's navigation) starts at the loading address.
    const stopGroups = ["loading", "middle", "unloading"];
    const stopGroupLabels = {
        loading: { add: "Dodaj utovar", hint: "Adresa utovara je početak rute vozača u aplikaciji.", empty: "Dodajte adresu utovara.", type: "Loading" },
        middle: { add: "Dodaj usputnu tačku", hint: "Granica, odmor, gorivo ili druga tačka između utovara i istovara.", empty: "Nema usputnih tačaka.", type: "Border" },
        unloading: { add: "Dodaj istovar", hint: "Adresa istovara je cilj rute.", empty: "Dodajte adresu istovara.", type: "Unloading" }
    };

    function stopGroupOf(type) {
        if (type === "Loading" || type === "LoadingAndUnloading") return "loading";
        if (type === "Unloading") return "unloading";
        return "middle";
    }

    function cardGroup(card) {
        return stopGroupOf(card.querySelector('[data-stop-field="type"]')?.value || "Other");
    }

    function orderedStopCards() {
        const cards = getStopCards();
        return stopGroups.flatMap(group => cards.filter(card => cardGroup(card) === group));
    }

    function setStopTab(group) {
        state.stopTab = stopGroups.includes(group) ? group : "loading";
        renderStopTabs();
    }

    function renderStopTabs() {
        const cards = getStopCards();
        document.querySelectorAll("[data-stop-tab]").forEach(tab => {
            const active = tab.dataset.stopTab === state.stopTab;
            tab.classList.toggle("is-active", active);
            tab.setAttribute("aria-selected", String(active));
        });
        stopGroups.forEach(group => {
            const count = document.querySelector(`[data-stop-count="${group}"]`);
            if (count) count.textContent = String(cards.filter(card => cardGroup(card) === group).length);
        });
        cards.forEach(card => { card.hidden = cardGroup(card) !== state.stopTab; });

        const labels = stopGroupLabels[state.stopTab];
        const visible = cards.filter(card => !card.hidden).length;
        if ($("addStopLabel")) $("addStopLabel").textContent = labels.add;
        if ($("stopTabHint")) $("stopTabHint").textContent = visible === 0 ? labels.empty : labels.hint;
    }

    function addStopInTab() {
        const card = createStop({ type: stopGroupLabels[state.stopTab].type });
        renderStopTabs();
        card?.querySelector('[data-stop-field="search"]')?.focus();
    }

    function collectStops() {
        return orderedStopCards().map(readStop);
    }

    function validateStops(showToast = true) {
        const cards = orderedStopCards();

        if (cards.length < 2) {
            if (showToast) {
                setActiveTab("stops");
                toast("warning", "Nalog mora imati najmanje dve transportne tačke.");
            }
            return false;
        }

        const stops = collectStops();
        let valid = true;

        const hasLoading = stops.some(stop =>
            stop.type === "Loading" || stop.type === "LoadingAndUnloading"
        );
        const hasUnloading = stops.some(stop =>
            stop.type === "Unloading" || stop.type === "LoadingAndUnloading"
        );

        if (!hasLoading || !hasUnloading) {
            valid = false;
            toast("warning", "Ruta mora imati najmanje jedan utovar i jedan istovar.");
        }

        cards.forEach((card, index) => {
            const stop = stops[index];

            const fields = {
                name: card.querySelector('[data-stop-field="name"]'),
                country: card.querySelector('[data-stop-field="country"]'),
                latitude: card.querySelector('[data-stop-field="latitude"]'),
                longitude: card.querySelector('[data-stop-field="longitude"]'),
                service: card.querySelector('[data-stop-field="service"]')
            };

            if (!validation()?.required(stop.name)) {
                setFieldError(fields.name, "Naziv je obavezan.");
                valid = false;
            }

            if (!validation()?.lat(stop.latitude)) {
                setFieldError(fields.latitude, "Latitude mora biti između -90 i 90.");
                valid = false;
            }

            if (!validation()?.lon(stop.longitude)) {
                setFieldError(fields.longitude, "Longitude mora biti između -180 i 180.");
                valid = false;
            }

            // 0 / 0 is not a place: the driver's navigation would have no start or destination.
            if (!stop.latitude && !stop.longitude) {
                setFieldError(card.querySelector('[data-stop-field="search"]'), "Izaberite lokaciju iz pretrage (koordinate nisu popunjene).");
                valid = false;
            }

            if (!/^[A-Z]{2}$/.test(stop.countryCode || "")) {
                setFieldError(fields.country, "Država mora biti ISO kod od 2 slova.");
                valid = false;
            }

            if (!Number.isInteger(stop.serviceMinutes) ||
                stop.serviceMinutes < 0 ||
                stop.serviceMinutes > 1440) {
                setFieldError(fields.service, "Vreme servisa mora biti 0–1440 minuta.");
                valid = false;
            }
        });

        if (!valid && showToast) {
            setActiveTab("stops");
            // Show the tab of the first stop with an error.
            const firstInvalid = cards.find(card => [...card.querySelectorAll(".pm-error")].some(error => !error.hidden));
            if (firstInvalid) setStopTab(cardGroup(firstInvalid));
            toast("warning", "Proverite označena polja u transportnoj ruti.");
        }

        return valid;
    }

    function validateAll(showToast = true) {
        clearErrors();

        if (!validateBasic(showToast)) return false;
        if (!validateCargo(showToast)) return false;
        if (!validateStops(showToast)) return false;

        return true;
    }

    function getStopDisplayTitle(type, index) {
        const normalized = String(type || "").trim();
        if (normalized === "Loading" || normalized === "LoadingAndUnloading") {
            return "UTOVAR";
        }
        if (normalized === "Unloading") {
            return "ISTOVAR";
        }
        return `Tačka ${index + 1}`;
    }

    function updateStopCardTitle(card, index) {
        const titleNode = card.querySelector("[data-stop-title]");
        if (!titleNode) {
            return;
        }

        const type = card.querySelector('[data-stop-field="type"]')?.value || "Other";
        titleNode.textContent = getStopDisplayTitle(type, index);
    }

    function createStop(data = {}) {
        const container = $("stops");
        if (!container) return null;

        const index = state.stopIndex++;
        const card = document.createElement("article");
        card.className = "pm-card";
        card.dataset.stopCard = "true";

        const header = document.createElement("header");
        header.className = "pm-card-header";

        const heading = document.createElement("div");

        const title = document.createElement("h3");
        title.className = "pm-card-title";

        const titleText = document.createElement("span");
        titleText.dataset.stopTitle = "true";
        title.appendChild(titleText);

        const subtitle = document.createElement("p");
        subtitle.className = "pm-card-subtitle";
        subtitle.textContent = "Lokacija, operacija i planirano vreme.";

        heading.append(title, subtitle);

        const actions = document.createElement("div");
        actions.className = "pm-card-actions";

        const remove = document.createElement("button");
        remove.type = "button";
        remove.className = "pm-btn pm-btn-danger pm-btn-sm";
        remove.textContent = "Ukloni";
        remove.dataset.removeStop = "true";
        actions.appendChild(remove);

        header.append(heading, actions);

        const body = document.createElement("div");
        body.className = "pm-card-body";

        const grid1 = document.createElement("div");
        grid1.className = "pm-form-grid pm-form-grid-3";

        const type = createField(index, "type", "Tip *", "select");
        state.stopTypes.forEach(([value, label]) => {
            const option = document.createElement("option");
            option.value = value;
            option.textContent = label;
            type.input.appendChild(option);
        });
        type.input.addEventListener("change", () => {
            updateStopCardTitle(card, index);
            // Another type may belong to another tab: follow the card there.
            setStopTab(cardGroup(card));
        });

        // Location search: picking a suggestion fills the coordinates (the driver's route needs them).
        const search = createField(index, "search", "Pretraga lokacije * (mesto, firma, adresa)");
        search.input.autocomplete = "off";
        search.input.placeholder = "npr. Novi Sad, Primorska 84";
        const results = document.createElement("div");
        results.className = "pm-stop-search-results";
        results.hidden = true;
        search.wrapper.classList.add("pm-stop-search");
        search.wrapper.appendChild(results);
        bindLocationSearch(card, search.input, results);

        const name = createField(index, "name", "Naziv *");
        const city = createField(index, "city", "Grad");
        grid1.append(type.wrapper, name.wrapper, city.wrapper);

        const grid2 = document.createElement("div");
        grid2.className = "pm-form-grid pm-form-grid-3 pm-mt-4";
        const address = createField(index, "address", "Adresa");
        const country = createField(index, "country", "Država *");
        const service = createField(index, "service", "Servis (min) *", "number");
        service.input.min = "0";
        service.input.max = "1440";
        service.input.step = "1";
        service.input.value = "30";
        country.input.maxLength = 2;
        country.input.value = "RS";
        grid2.append(address.wrapper, country.wrapper, service.wrapper);

        const grid3 = document.createElement("div");
        grid3.className = "pm-form-grid pm-form-grid-3 pm-mt-4";
        const planned = createField(index, "planned", "Planirano vreme", "datetime-local");
        const latitude = createField(index, "latitude", "Latitude * (iz pretrage)", "number");
        const longitude = createField(index, "longitude", "Longitude * (iz pretrage)", "number");
        latitude.input.step = "any";
        longitude.input.step = "any";
        grid3.append(planned.wrapper, latitude.wrapper, longitude.wrapper);

        const notes = createField(index, "notes", "Napomena", "textarea");
        notes.input.rows = 3;

        body.append(search.wrapper, grid1, grid2, grid3, notes.wrapper);
        card.append(header, body);

        setStopValues(card, data);
        updateStopCardTitle(card, index);

        remove.addEventListener("click", () => {
            if (getStopCards().length <= 2) {
                toast("warning", "Nalog mora zadržati najmanje dve transportne tačke.");
                return;
            }

            card.remove();
            renumberStops();
            renderStopTabs();
            updateReview();
        });

        container.appendChild(card);
        renumberStops();
        renderStopTabs();
        return card;
    }

    // Suggestions from api/geocode (installed place index); a pick fills name, address, city
    // and coordinates of the stop.
    function bindLocationSearch(card, input, results) {
        let timer = 0;
        let lastQuery = "";

        const hide = () => { results.hidden = true; results.replaceChildren(); };
        const pick = (place) => {
            const set = (field, value) => {
                const element = card.querySelector(`[data-stop-field="${field}"]`);
                if (element) element.value = value;
            };
            const parts = String(place.displayName || "").split(",").map(part => part.trim()).filter(Boolean);
            set("latitude", Number(place.lat).toFixed(6));
            set("longitude", Number(place.lon).toFixed(6));
            set("address", place.displayName || "");
            // A place (city, town, village) is its own city; a company or street lies in the last part.
            const isPlace = ["city", "town", "village", "hamlet", "suburb"].includes(place.type);
            if (!stopValue(card, "city") && parts.length) set("city", isPlace ? parts[0] : parts[parts.length - 1]);
            if (!stopValue(card, "name") && parts.length) set("name", parts[0]);
            input.value = place.displayName || "";
            setFieldError(input, "");
            hide();
            updateReview();
        };

        input.addEventListener("input", () => {
            window.clearTimeout(timer);
            const query = input.value.trim();
            if (query.length < 2) { hide(); return; }
            timer = window.setTimeout(async () => {
                lastQuery = query;
                try {
                    const response = await fetch(`/api/geocode?q=${encodeURIComponent(query)}&limit=6`, { headers: { Accept: "application/json" }, credentials: "same-origin" });
                    const places = response.ok ? await response.json() : [];
                    if (query !== lastQuery) return;
                    results.replaceChildren(...(places.length ? places.map(place => {
                        const option = document.createElement("button");
                        option.type = "button";
                        option.className = "pm-stop-search-option";
                        option.textContent = place.displayName;
                        option.addEventListener("click", () => pick(place));
                        return option;
                    }) : [Object.assign(document.createElement("div"), { className: "pm-help pm-stop-search-empty", textContent: "Nema rezultata. Unesite mesto ili koordinate ručno." })]));
                    results.hidden = false;
                } catch {
                    hide();
                }
            }, 300);
        });
        input.addEventListener("keydown", event => { if (event.key === "Escape") hide(); });
        input.addEventListener("blur", () => window.setTimeout(hide, 200));
    }

    function createField(index, field, label, type = "text") {
        const wrapper = document.createElement("div");
        wrapper.className = "pm-field";

        const inputId = `stop-${index}-${field}`;

        const labelElement = document.createElement("label");
        labelElement.className = "pm-label";
        labelElement.htmlFor = inputId;
        labelElement.textContent = label;

        let input;
        if (type === "select") {
            input = document.createElement("select");
            input.className = "pm-select";
        } else if (type === "textarea") {
            input = document.createElement("textarea");
            input.className = "pm-textarea";
        } else {
            input = document.createElement("input");
            input.className = "pm-input";
            input.type = type;
        }

        input.id = inputId;
        input.dataset.stopField = field;

        const error = document.createElement("div");
        error.id = `${inputId}-error`;
        error.className = "pm-error";
        error.hidden = true;

        wrapper.append(labelElement, input, error);
        return { wrapper, input };
    }

    function setStopValues(card, data) {
        const set = (field, value) => {
            const element = card.querySelector(`[data-stop-field="${field}"]`);
            if (element && value !== undefined && value !== null) {
                element.value = value;
            }
        };

        set("type", data.type || "Other");
        set("name", data.name || "");
        set("address", data.address || "");
        set("city", data.city || "");
        set("country", data.countryCode || "RS");
        set("service", data.serviceMinutes ?? 30);
        set("latitude", data.latitude);
        set("longitude", data.longitude);
        set("notes", data.notes || "");
        set("search", data.address || data.name || "");

        if (data.plannedAt) {
            const date = new Date(data.plannedAt);
            if (!Number.isNaN(date.getTime())) {
                const offset = date.getTimezoneOffset();
                set("planned", new Date(date.getTime() - offset * 60000).toISOString().slice(0, 16));
            }
        }
    }

    // Multi-stop orders: the server suggests the quickest order (road time from our OSRM), keeping
    // loading before waypoints before unloading; the cards are rearranged and nothing is saved.
    async function optimizeStops() {
        const button = $("optimizeStops");
        const cards = orderedStopCards();
        if (cards.length < 3) {
            toast("info", "Optimizacija ima smisla od tri tačke naviše.");
            return;
        }

        const stops = cards.map(readStop);
        if (stops.some(stop => !stop.latitude && !stop.longitude)) {
            toast("warning", "Svaka tačka mora imati lokaciju iz pretrage.");
            return;
        }

        button.disabled = true;
        try {
            const response = await fetch("/api/business/orders/stop-order", {
                method: "POST",
                headers: { "Content-Type": "application/json", "Accept": "application/json" },
                credentials: "same-origin",
                body: JSON.stringify({ stops: stops.map(stop => ({ latitude: stop.latitude, longitude: stop.longitude, type: stop.type })) })
            });
            const data = await response.json().catch(() => null);
            if (!response.ok || !Array.isArray(data?.order)) {
                throw new Error(data?.message || "Redosled nije moguće izračunati.");
            }

            const container = $("stops");
            data.order.forEach(index => container.appendChild(cards[index]));
            renumberStops();
            renderStopTabs();
            updateReview();
            toast("success", data.message);
        } catch (error) {
            toast("error", error.message);
        } finally {
            button.disabled = false;
        }
    }

    function renumberStops() {
        getStopCards().forEach((card, index) => {
            updateStopCardTitle(card, index);
        });
    }

    function updateReview() {
        const priority = $("priority");
        const priorityText = priority?.options[priority.selectedIndex]?.text || "Normalan";

        $("reviewOrderNumber").value = $("orderNumber")?.value.trim() || "—";
        $("reviewCustomerName").value = $("customerName")?.value.trim() || "—";
        $("reviewPriority").value = priorityText;
        $("reviewWeight").value = $("cargoWeightTons")?.value ? `${$("cargoWeightTons").value} t` : "—";
        $("reviewVolume").value = $("cargoVolumeM3")?.value ? `${$("cargoVolumeM3").value} m³` : "—";
        $("reviewPallets").value = $("pallets")?.value || "—";
        $("reviewHazmat").value = $("hazmat")?.checked ? "Da" : "Ne";

        const driverSelect = $("driverId");
        $("reviewDriver").value = driverSelect?.value ? driverSelect.options[driverSelect.selectedIndex].text : "Bez vozača";
        const currency = $("currency")?.value || "EUR";
        const price = nullableNumber("transportPrice");
        const earning = driverEarning();
        $("reviewPrice").value = price === null
            ? "—"
            : `${formatMoney(price, currency)}${earning === null ? "" : ` · vozač ${formatMoney(earning, currency)}`}`;
        const advanceEur = nullableNumber("advanceAmountEur");
        const advanceRsd = nullableNumber("advanceAmountRsd");
        $("reviewAdvanceEur").value = advanceEur === null ? "—" : formatMoney(advanceEur, "EUR");
        $("reviewAdvanceRsd").value = advanceRsd === null ? "—" : formatMoney(advanceRsd, "RSD");

        const reviewStops = $("reviewStops");
        if (!reviewStops) return;

        reviewStops.replaceChildren();

        collectStops().forEach((stop, index) => {
            const item = document.createElement("article");
            item.className = "pm-card";

            const body = document.createElement("div");
            body.className = "pm-card-body";

            const label = document.createElement("div");
            label.className = "pm-label";
            const stopTypeLabel = {
                Loading: "UTOVAR",
                Unloading: "ISTOVAR",
                LoadingAndUnloading: "UTOVAR + ISTOVAR",
                Other: "OSTALO",
                Border: "GRANICA",
                Rest: "ODMOR",
                Fuel: "GORIVO"
            }[stop.type] || "TAČKA";
            label.textContent = `${stopTypeLabel} · tačka ${index + 1}`;

            const name = document.createElement("strong");
            name.textContent = stop.name || "Bez naziva";

            const address = document.createElement("div");
            address.className = "pm-help";
            address.textContent = [stop.address, stop.city, stop.countryCode]
                .filter(Boolean)
                .join(", ") || "Lokacija nije navedena";

            body.append(label, name, address);
            item.appendChild(body);
            reviewStops.appendChild(item);
        });
    }

    function buildPayload() {
        return {
            orderNumber: valueOf("orderNumber"),
            customerName: valueOf("customerName"),
            priority: $("priority")?.value || "Normal",
            cargoDescription: valueOf("cargoDescription") || null,
            cargoWeightTons: nullableNumber("cargoWeightTons"),
            cargoVolumeM3: nullableNumber("cargoVolumeM3"),
            pallets: nullableInteger("pallets"),
            hazmat: $("hazmat")?.checked === true,
            driverId: $("driverId")?.value || null,
            transportPrice: nullableNumber("transportPrice"),
            driverEarningPercent: nullableNumber("driverEarningPercent"),
            advanceAmountEur: nullableNumber("advanceAmountEur"),
            advanceAmountRsd: nullableNumber("advanceAmountRsd"),
            currency: $("currency")?.value || "EUR",
            stops: collectStops()
        };
    }

    function formatMoney(amount, currency) {
        return `${new Intl.NumberFormat("sr-Latn-RS", { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(amount)} ${currency}`;
    }

    // Same rounding as the server: price × percent / 100, two decimals.
    function driverEarning() {
        const price = nullableNumber("transportPrice");
        const percent = nullableNumber("driverEarningPercent");
        if (price === null || percent === null || !Number.isFinite(price) || !Number.isFinite(percent)) return null;
        return Math.round(price * percent) / 100;
    }

    function updateEarningHint() {
        const hint = $("driverEarningAmount");
        if (!hint) return;
        const earning = driverEarning();
        hint.textContent = earning === null ? "Zarada: —" : `Zarada: ${formatMoney(earning, $("currency")?.value || "EUR")}`;
    }

    function updateDriverHint() {
        const hint = $("driverVehicleHint");
        const select = $("driverId");
        if (!hint || !select) return;
        const option = select.options[select.selectedIndex];
        hint.textContent = select.value
            ? (option?.dataset.vehicle ? `Vozi ${option.dataset.vehicle}` : "Vozaču nije dodeljeno vozilo (strana Vozila).")
            : "Kamion i prikolica idu uz vozača (dodela na strani Vozila).";
    }

    // The drivers (with the vehicle each one drives now) come with the page (Orders/New.cshtml.cs);
    // here only the chosen one is set and the hint under the list follows it.
    function loadDrivers(selectedId) {
        const select = $("driverId");
        if (!select) return;
        if (selectedId) select.value = String(selectedId);

        updateDriverHint();
        updateReview();
    }

    function valueOf(id) {
        return $(id)?.value.trim() || "";
    }

    function nullableNumber(id) {
        const value = valueOf(id);
        return value === "" ? null : Number(value);
    }

    function nullableInteger(id) {
        const value = valueOf(id);
        return value === "" ? null : Number.parseInt(value, 10);
    }

    async function saveOrder(event) {
        event.preventDefault();

        if (!validateAll(true)) return;

        const button = $("saveOrder");
        if (!button) return;

        const original = button.innerHTML;
        button.disabled = true;
        button.textContent = "Čuvanje…";

        try {
            const response = await fetch(state.editId ? `/api/business/orders/${encodeURIComponent(state.editId)}` : "/api/business/orders", {
                method: state.editId ? "PUT" : "POST",
                headers: {
                    "Content-Type": "application/json",
                    "Accept": "application/json"
                },
                credentials: "same-origin",
                body: JSON.stringify(buildPayload())
            });

            const data = await response.json().catch(() => null);

            if (!response.ok) {
                throw new Error(
                    data?.message ||
                    data?.title ||
                    "Transportni nalog nije moguće sačuvati."
                );
            }

            toast("success", state.editId ? "Transportni nalog je uspešno izmenjen." : "Transportni nalog je uspešno kreiran.");

            window.setTimeout(() => {
                window.location.href = "/orders";
            }, 700);
        } catch (error) {
            console.error("[Orders New] Create order failed:", error);
            toast("error", error?.message || "Greška pri čuvanju transportnog naloga.");
        } finally {
            button.disabled = false;
            button.innerHTML = original;
            root.icons?.refresh?.(button);
        }
    }

    function nextTab(tabName) {
        if (tabName === "cargo" && !validateBasic(true)) return;
        if (tabName === "stops" && (!validateBasic(true) || !validateCargo(true))) return;
        if (tabName === "review" && !validateAll(true)) return;

        setActiveTab(tabName);
    }

    function bind() {
        const form = $("orderForm");
        if (!form || state.initialized) return;

        state.initialized = true;

        document.querySelectorAll("[data-order-tab]").forEach(tab => {
            tab.addEventListener("click", () => nextTab(tab.dataset.orderTab));
            tab.addEventListener("keydown", event => {
                if (event.key === "ArrowRight" || event.key === "ArrowDown") {
                    event.preventDefault();
                    const index = tabs.indexOf(tab.dataset.orderTab);
                    nextTab(tabs[(index + 1) % tabs.length]);
                    document.querySelector(`[data-order-tab="${tabs[(index + 1) % tabs.length]}"]`)?.focus();
                }

                if (event.key === "ArrowLeft" || event.key === "ArrowUp") {
                    event.preventDefault();
                    const index = tabs.indexOf(tab.dataset.orderTab);
                    nextTab(tabs[(index - 1 + tabs.length) % tabs.length]);
                    document.querySelector(`[data-order-tab="${tabs[(index - 1 + tabs.length) % tabs.length]}"]`)?.focus();
                }
            });
        });

        document.querySelectorAll("[data-order-next]").forEach(button => {
            button.addEventListener("click", () => nextTab(button.dataset.orderNext));
        });

        document.querySelectorAll("[data-order-prev]").forEach(button => {
            button.addEventListener("click", () => setActiveTab(button.dataset.orderPrev));
        });

        $("addStop")?.addEventListener("click", addStopInTab);
        $("optimizeStops")?.addEventListener("click", optimizeStops);

        // "Dodaj tačku" adds a point right away when there is none yet.
        document.querySelectorAll("[data-stop-tab]").forEach(tab => {
            tab.addEventListener("click", () => {
                setStopTab(tab.dataset.stopTab);
                if (tab.dataset.stopTab === "middle" && !getStopCards().some(card => cardGroup(card) === "middle")) {
                    addStopInTab();
                }
            });
        });

        form.addEventListener("submit", saveOrder);

        [
            "orderNumber",
            "customerName",
            "priority",
            "cargoDescription",
            "cargoWeightTons",
            "cargoVolumeM3",
            "pallets",
            "hazmat",
            "driverId",
            "transportPrice",
            "currency",
            "driverEarningPercent",
            "advanceAmountEur",
            "advanceAmountRsd"
        ].forEach(id => {
            $(id)?.addEventListener("input", updateReview);
            $(id)?.addEventListener("change", updateReview);
        });

        ["transportPrice", "driverEarningPercent", "currency"].forEach(id => {
            $(id)?.addEventListener("input", updateEarningHint);
            $(id)?.addEventListener("change", updateEarningHint);
        });
        $("driverId")?.addEventListener("change", updateDriverHint);

        // A customer from the register brings its currency (the field stays free to change).
        $("customerName")?.addEventListener("change", () => {
            const name = $("customerName").value.trim().toLocaleLowerCase("sr");
            const option = [...document.querySelectorAll("#customerList option")]
                .find(o => o.value.trim().toLocaleLowerCase("sr") === name);
            const currency = $("currency");
            if (option?.dataset.currency && currency && [...currency.options].some(o => o.value === option.dataset.currency)) {
                currency.value = option.dataset.currency;
                updateEarningHint();
            }
        });

        form.addEventListener("input", event => {
            if (event.target.matches("input, select, textarea")) {
                setFieldError(event.target, "");
            }
        });

        const editId = new URLSearchParams(window.location.search).get("id");
        if (editId) {
            loadOrder(editId);
        } else {
            createStop({ type: "Loading" });
            createStop({ type: "Unloading" });
            loadDrivers(null);
        }

        updateReview();
        setActiveTab("basic");
    }

    // "Izmeni" on /orders opens this form with ?id=: the saved order is loaded and saved back with PUT.
    async function loadOrder(id) {
        const priorities = ["Low", "Normal", "High", "Critical"];

        try {
            const response = await fetch(`/api/business/orders/${encodeURIComponent(id)}/details`, {
                headers: { "Accept": "application/json" },
                credentials: "same-origin"
            });
            if (!response.ok) {
                throw new Error(response.status === 404 ? "Nalog nije pronađen." : "Nalog nije moguće učitati.");
            }

            const { order, stops } = await response.json();
            state.editId = order.id;

            $("orderNumber").value = order.orderNumber;
            $("customerName").value = order.customerName;
            $("priority").value = priorities[order.priority] || "Normal";
            $("cargoDescription").value = order.cargoDescription || "";
            $("cargoWeightTons").value = order.cargoWeightTons ?? "";
            $("cargoVolumeM3").value = order.cargoVolumeM3 ?? "";
            $("pallets").value = order.pallets ?? "";
            $("hazmat").checked = order.hazmat === true;
            $("transportPrice").value = order.transportPrice ?? "";
            $("driverEarningPercent").value = order.driverEarningPercent ?? "";
            $("advanceAmountEur").value = order.advanceAmountEur ?? (order.currency === "RSD" ? "" : order.advanceAmount ?? "");
            $("advanceAmountRsd").value = order.advanceAmountRsd ?? (order.currency === "RSD" ? order.advanceAmount ?? "" : "");
            $("currency").value = order.currency || "EUR";
            updateEarningHint();

            $("stops")?.replaceChildren();
            state.stopIndex = 0;
            stops.forEach(stop => createStop({ ...stop, type: state.stopTypes[stop.type]?.[0] || "Other" }));
            loadDrivers(order.driverId || null);
            updateReview();
        } catch (error) {
            toast("error", error.message);
            createStop({ type: "Loading" });
            createStop({ type: "Unloading" });
            loadDrivers(null);
        }
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", bind, { once: true });
    } else {
        bind();
    }

    window.ProMapOrdersNew = {
        reset() {
            $("orderForm")?.reset();
            $("stops")?.replaceChildren();
            state.stopIndex = 0;
            clearErrors();
            createStop({ type: "Loading" });
            createStop({ type: "Unloading" });
            setActiveTab("basic");
            updateReview();
        },
        addStop() {
            setActiveTab("stops");
            addStopInTab();
        },
        collectStops,
        buildPayload,
        setActiveTab,
        validate: validateAll
    };
})();
