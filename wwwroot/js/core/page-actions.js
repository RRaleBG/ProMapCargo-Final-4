// Small page actions without inline handlers (strict CSP):
// - [data-print]: print the page (the invoice sheet; "Sačuvaj kao PDF" in the print dialog);
// - form[data-confirm]: ask before sending (e.g. "Storniraj");
// - [data-copy="#input"]: copy the input's text (the customer's tracking link);
// - ProMapCargo.confirm(text) / ProMapCargo.prompt(text): the app's own question dialog,
//   used instead of the browser's confirm()/prompt() so every question looks like the rest of the app.
(function () {
    "use strict";
    const root = window.ProMapCargo = window.ProMapCargo || {};

    let dialog = null;

    function build() {
        dialog = document.createElement("dialog");
        dialog.className = "pm-dialog pm-confirm-dialog";
        dialog.setAttribute("aria-labelledby", "pmConfirmText");
        dialog.innerHTML =
            '<form method="dialog">' +
            '<p class="pm-confirm-text" id="pmConfirmText"></p>' +
            '<input class="pm-confirm-input" type="text" autocomplete="off" hidden />' +
            '<div class="pm-confirm-actions">' +
            '<button type="submit" class="pm-btn pm-btn-secondary" value="cancel">Odustani</button>' +
            '<button type="submit" class="pm-btn pm-btn-primary" value="ok">U redu</button>' +
            "</div></form>";
        document.body.appendChild(dialog);
        return dialog;
    }

    // One question at a time; resolves with the typed text (prompt), true (confirm) or null/false.
    function ask(text, { input = false, placeholder = "", okText = "U redu", danger = false } = {}) {
        const box = dialog || build();
        if (box.open) box.close("cancel");
        const field = box.querySelector(".pm-confirm-input");
        const ok = box.querySelector('button[value="ok"]');
        box.querySelector(".pm-confirm-text").textContent = String(text ?? "");
        field.hidden = !input;
        field.value = "";
        field.placeholder = placeholder;
        ok.textContent = okText;
        ok.classList.toggle("pm-btn-danger", danger);
        ok.classList.toggle("pm-btn-primary", !danger);

        return new Promise(resolve => {
            box.addEventListener("close", () => {
                const accepted = box.returnValue === "ok";
                resolve(input ? (accepted ? field.value.trim() : null) : accepted);
            }, { once: true });
            box.returnValue = "";
            box.showModal();
            (input ? field : ok).focus();
        });
    }

    root.confirm = (text, options) => ask(text, { okText: "Potvrdi", ...options });
    root.prompt = (text, options) => ask(text, { ...options, input: true });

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
            if (root.toast) root.toast.success("Link je kopiran.");
            else copy.textContent = "Kopirano";
        }
    });

    // Ask first; after "Potvrdi" send the form again with the same button (its name/value go along).
    document.addEventListener("submit", async event => {
        const form = event.target.closest("form[data-confirm]");
        if (!form) return;
        if (form.dataset.confirmed === "1") {
            delete form.dataset.confirmed;
            return;
        }
        event.preventDefault();
        const submitter = event.submitter;
        if (!await root.confirm(form.dataset.confirm, { danger: true })) return;
        form.dataset.confirmed = "1";
        form.requestSubmit(submitter && submitter.form === form ? submitter : undefined);
    }, true);
})();
