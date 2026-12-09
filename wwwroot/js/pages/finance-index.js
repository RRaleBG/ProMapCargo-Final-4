(() => {
    "use strict";

    // Finansije. The server renders everything and takes every change through the page model
    // (Pages/Finance/Index.cshtml.cs: handler Cost for "Novi trošak", Review for Odobri / Odbij).
    // This script only opens the form, shows the fuel and card fields, fills the fuel amount,
    // shows the receipt's name, and lets a pending cost of the side list be found in the ledger.

    const root = document.querySelector('[data-module="finance"]');
    if (!root) return;

    const $ = id => document.getElementById(id);
    const toast = window.ProMapCargo?.toast;
    const modal = $("expenseModal");
    const form = $("expenseForm");
    if (!modal || !form) return;

    const field = name => form.elements[`NewCost.${name}`];
    const isFuel = () => field("Category").value === "Fuel";
    const isCash = () => field("PaymentMethod").value === "cash";

    function updateFields() {
        $("fuelSpecificFields").style.display = isFuel() ? "" : "none";
        $("expenseCardField").style.display = isCash() ? "none" : "";
    }

    function openModal() {
        // Now, as the field shows it (Belgrade time on the server's side).
        if (!$("expenseDate").value) {
            const now = new Date();
            $("expenseDate").value = new Date(now.getTime() - now.getTimezoneOffset() * 60000).toISOString().slice(0, 16);
        }
        updateFields();
        modal.classList.add("open");
        modal.setAttribute("aria-hidden", "false");
        document.body.style.overflow = "hidden";
    }

    // "Novi trošak": an empty form, not the values left from a correction.
    function resetForm() {
        form.reset();
        $("expenseId").value = "";
        $("expenseDate").value = "";
        $("expenseReceiptName").textContent = "Dodaj račun ili dokument";
        $("expenseModalTitle").textContent = "Novi putni trošak";
        $("expenseModalSubtitle").textContent = "Evidentiraj trošak aktivne ture.";
        $("expenseSubmit").textContent = "Sačuvaj trošak";
        updateFields();
    }

    // Belgrade wall time for the datetime-local field (the server reads it as company time).
    function belgradeLocal(iso) {
        const parts = new Intl.DateTimeFormat("sv-SE", {
            timeZone: "Europe/Belgrade", year: "numeric", month: "2-digit", day: "2-digit",
            hour: "2-digit", minute: "2-digit", hour12: false,
        }).format(new Date(iso));
        return parts.replace(" ", "T");
    }

    function editCost(button) {
        resetForm();
        const data = button.dataset;
        $("expenseId").value = data.editId;
        field("Category").value = data.editCategory || "Other";
        field("Amount").value = data.editAmount || "";
        field("Currency").value = data.editCurrency || "EUR";
        field("PaymentMethod").value = data.editPayment || "";
        field("CardLabel").value = data.editCard || "";
        field("Notes").value = data.editNotes || "";
        field("Location").value = data.editLocation || "";
        field("Quantity").value = data.editQuantity || "";
        field("UnitPrice").value = data.editUnitPrice || "";
        field("OdometerKm").value = data.editOdometer || "";
        field("VehicleId").value = data.editVehicle || "";
        field("TripId").value = data.editTrip || "";
        if (data.editAt) $("expenseDate").value = belgradeLocal(data.editAt);
        $("expenseModalTitle").textContent = "Izmena troška";
        $("expenseModalSubtitle").textContent = "Ispravite iznos, kategoriju ili način plaćanja. Izmenjen trošak se vraća na proveru.";
        $("expenseSubmit").textContent = "Sačuvaj izmenu";
        updateFields();
        openModal();
    }

    function closeModal() {
        modal.classList.remove("open");
        modal.setAttribute("aria-hidden", "true");
        document.body.style.overflow = "";
    }

    // Fuel: liters and price per liter fill the amount field (it stays editable).
    function fillFuelAmount() {
        const quantity = Number(field("Quantity").value);
        const price = Number(field("UnitPrice").value);
        if (isFuel() && quantity > 0 && price > 0) field("Amount").value = (quantity * price).toFixed(2);
    }

    root.addEventListener("click", event => {
        // A pending cost of the side list: found in the ledger.
        const pending = event.target.closest("[data-search-for]");
        if (pending) {
            window.jQuery("#financeCategoryFilter").val("").trigger("change");
            window.jQuery("#financeStatusFilter").val("Pending").trigger("change");
            window.jQuery("#financeSearch").val(pending.dataset.searchFor).trigger("input");
            $("financeTransactionTable").scrollIntoView({ behavior: "smooth", block: "start" });
            return;
        }

        // "Izmeni" in a ledger row: the same form, filled with that cost.
        const edit = event.target.closest("[data-edit-cost]");
        if (edit) { editCost(edit); return; }

        if (event.target.closest("[data-close-expense-modal]")) closeModal();
    });

    $("openExpenseModal")?.addEventListener("click", () => { resetForm(); openModal(); });
    document.addEventListener("keydown", event => {
        if (event.key === "Escape" && modal.classList.contains("open")) closeModal();
    });

    field("Category").addEventListener("change", updateFields);
    field("PaymentMethod").addEventListener("change", updateFields);
    field("Quantity").addEventListener("input", fillFuelAmount);
    field("UnitPrice").addEventListener("input", fillFuelAmount);
    $("expenseReceiptButton").addEventListener("click", () => $("expenseReceipt").click());
    $("expenseReceipt").addEventListener("change", () => {
        const file = $("expenseReceipt").files[0];
        $("expenseReceiptName").textContent = file ? `${file.name} · ${Math.round(file.size / 1024)} KB` : "Dodaj račun ili dokument";
    });

    // The form goes to the server as it is; only an empty amount is stopped here.
    form.addEventListener("submit", event => {
        if (!(Number(field("Amount").value) > 0)) {
            event.preventDefault();
            toast?.show({ title: "Nedostaje iznos", text: "Unesite iznos troška veći od nule." }, "warning");
            field("Amount").focus();
            return;
        }

        const button = form.querySelector('button[type="submit"]');
        button.disabled = true;
        button.textContent = "Čuvanje...";
    });

    updateFields();
})();
