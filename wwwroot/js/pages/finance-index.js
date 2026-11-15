(() => {
    "use strict";

    // Finansije. The server renders the counters, the trips, the fuel card, the balance and the
    // ledger (Pages/Finance/Index.cshtml, FinanceQueries.BoardAsync). This script only filters the
    // ledger, runs the "Novi trošak" form and sends approve/reject; after a write the page is
    // read again from the server.

    const root = document.querySelector('[data-module="finance"]');
    if (!root) return;

    const $ = id => document.getElementById(id);
    const http = window.ProMapCargo.http;
    const toast = window.ProMapCargo?.toast;
    const rows = () => [...root.querySelectorAll("tr[data-cost-id]")];
    const modal = $("expenseModal");
    const form = $("expenseForm");

    const reload = () => { window.location.href = root.dataset.self || "/finance"; };
    const fail = (title, error) => toast?.show({ title, text: error?.message || "Pokušajte ponovo." }, "danger");

    // ---- Ledger ----

    function applyFilter() {
        const text = ($("financeSearch").value || "").trim().toLowerCase();
        const category = $("financeCategoryFilter").value;
        const status = $("financeStatusFilter").value;
        let shown = 0;
        rows().forEach(row => {
            const visible = (!category || row.dataset.category === category) && (!status || row.dataset.status === status) && (!text || (row.dataset.search || "").includes(text));
            row.hidden = !visible;
            if (visible) shown++;
        });
        $("financeTableEmpty").style.display = shown === 0 ? "block" : "";
    }

    async function review(button) {
        const pair = [...button.parentElement.querySelectorAll("[data-review]")];
        pair.forEach(item => { item.disabled = true; });
        try {
            await http.post(`/api/finance/costs/${encodeURIComponent(button.dataset.id)}/status`, { status: button.dataset.review });
            reload();
        } catch (error) {
            fail("Status troška nije promenjen", error?.status === 403 ? new Error("Odobravanje je dozvoljeno dispečeru i administratoru.") : error);
            pair.forEach(item => { item.disabled = false; });
        }
    }

    // ---- "Novi trošak" ----

    const isFuel = () => form.elements.category.value === "Fuel";
    const isCash = () => form.elements.paymentMethod.value === "cash";

    function updateFields() {
        $("fuelSpecificFields").style.display = isFuel() ? "" : "none";
        $("expenseCardField").style.display = isCash() ? "none" : "";
    }

    function openModal() {
        // The device's own clock, as the field is read in the device's time zone.
        if (!$("expenseDate").value) {
            const now = new Date();
            $("expenseDate").value = new Date(now.getTime() - now.getTimezoneOffset() * 60000).toISOString().slice(0, 16);
        }
        updateFields();
        modal.classList.add("open");
        modal.setAttribute("aria-hidden", "false");
        document.body.style.overflow = "hidden";
    }

    function closeModal() {
        modal.classList.remove("open");
        modal.setAttribute("aria-hidden", "true");
        document.body.style.overflow = "";
    }

    // Fuel: liters and price per liter fill the amount field (it stays editable).
    function fillFuelAmount() {
        const quantity = Number(form.elements.quantity.value);
        const price = Number(form.elements.unitPrice.value);
        if (isFuel() && quantity > 0 && price > 0) form.elements.amount.value = (quantity * price).toFixed(2);
    }

    async function save() {
        const button = form.querySelector('button[type="submit"]');
        if (button.disabled) return;
        if (!(Number(form.elements.amount.value) > 0)) {
            toast?.show({ title: "Nedostaje iznos", text: "Unesite iznos troška veći od nule." }, "warning");
            form.elements.amount.focus();
            return;
        }

        // The fields of CostForm; what is hidden or left empty is not sent.
        const body = new FormData(form);
        if (!isFuel()) ["quantity", "unitPrice", "odometerKm", "vehicleId"].forEach(name => body.delete(name));
        if (isCash()) body.delete("cardLabel");
        [...body.entries()].forEach(([name, value]) => {
            if (value instanceof File ? value.size === 0 : !String(value).trim()) body.delete(name);
        });
        if ($("expenseDate").value) body.set("incurredAt", new Date($("expenseDate").value).toISOString());

        const label = button.textContent;
        button.disabled = true;
        button.textContent = "Čuvanje...";
        try {
            // A receipt of up to 10 MB on a slow line takes longer than the default 15 s.
            await http.post("/api/finance/costs", body, { timeoutMs: 120000 });
            reload();
        } catch (error) {
            fail("Trošak nije sačuvan", error);
            button.disabled = false;
            button.textContent = label;
        }
    }

    // ---- Events ----

    $("financeSearch").addEventListener("input", applyFilter);
    $("financeCategoryFilter").addEventListener("change", applyFilter);
    $("financeStatusFilter").addEventListener("change", applyFilter);

    root.addEventListener("click", event => {
        const reviewButton = event.target.closest("[data-review]");
        if (reviewButton) {
            review(reviewButton);
            return;
        }

        // A pending cost of the side list: found in the ledger.
        const pending = event.target.closest("[data-search-for]");
        if (pending) {
            $("financeSearch").value = pending.dataset.searchFor;
            $("financeCategoryFilter").value = "";
            $("financeStatusFilter").value = "Pending";
            applyFilter();
            $("financeTransactionTable").scrollIntoView({ behavior: "smooth", block: "start" });
            return;
        }

        if (event.target.closest("[data-close-expense-modal]")) closeModal();
    });

    $("openExpenseModal").addEventListener("click", openModal);
    document.addEventListener("keydown", event => {
        if (event.key === "Escape" && modal.classList.contains("open")) closeModal();
    });

    form.elements.category.addEventListener("change", updateFields);
    form.elements.paymentMethod.addEventListener("change", updateFields);
    form.elements.quantity.addEventListener("input", fillFuelAmount);
    form.elements.unitPrice.addEventListener("input", fillFuelAmount);
    $("expenseReceiptButton").addEventListener("click", () => $("expenseReceipt").click());
    $("expenseReceipt").addEventListener("change", () => {
        const file = $("expenseReceipt").files[0];
        $("expenseReceiptName").textContent = file ? `${file.name} · ${Math.round(file.size / 1024)} KB` : "Dodaj račun ili dokument";
    });
    form.addEventListener("submit", event => {
        event.preventDefault();
        save();
    });

    updateFields();
})();
