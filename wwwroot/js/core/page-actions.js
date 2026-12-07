// Small page actions without inline handlers (strict CSP):
// - [data-print]: print the page (the invoice sheet; "Sačuvaj kao PDF" in the print dialog);
// - form[data-confirm]: ask before sending (e.g. "Storniraj").
(function () {
    "use strict";

    document.addEventListener("click", event => {
        if (event.target.closest("[data-print]")) {
            event.preventDefault();
            window.print();
        }
    });

    document.addEventListener("submit", event => {
        const form = event.target.closest("form[data-confirm]");
        if (form && !window.confirm(form.dataset.confirm)) {
            event.preventDefault();
        }
    }, true);
})();
