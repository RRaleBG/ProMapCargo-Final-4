// Small page actions without inline handlers (strict CSP):
// - [data-print]: print the page (the invoice sheet; "Sačuvaj kao PDF" in the print dialog);
// - form[data-confirm]: ask before sending (e.g. "Storniraj");
// - [data-copy="#input"]: copy the input's text (the customer's tracking link).
(function () {
    "use strict";

    document.addEventListener("click", async event => {
        if (event.target.closest("[data-print]")) {
            event.preventDefault();
            window.print();
            return;
        }

        const copy = event.target.closest("[data-copy]");
        if (copy) {
            event.preventDefault();
            const input = document.querySelector(copy.dataset.copy);
            if (!input) return;
            try {
                await navigator.clipboard.writeText(input.value);
            } catch {
                input.select();
                document.execCommand("copy");
            }
            if (window.ProMapCargo?.toast) window.ProMapCargo.toast.success("Link je kopiran.");
            else copy.textContent = "Kopirano";
        }
    });

    document.addEventListener("submit", event => {
        const form = event.target.closest("form[data-confirm]");
        if (form && !window.confirm(form.dataset.confirm)) {
            event.preventDefault();
        }
    }, true);
})();
