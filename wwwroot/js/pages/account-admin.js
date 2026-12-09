// Korisnici i pristup: tabs (users / roles / audit), the "Novi korisnik" dialog (opens by itself
// after a refused try), the chosen picture's name in the file boxes. A file, not inline (CSP).
(function () {
    "use strict";

    function bind() {
        const tabs = Array.from(document.querySelectorAll("[data-tab-target]"));
        const panels = Array.from(document.querySelectorAll("[data-tab-panel]"));
        tabs.forEach(tab => tab.addEventListener("click", () => {
            const target = tab.getAttribute("data-tab-target");
            tabs.forEach(item => {
                const active = item === tab;
                item.classList.toggle("is-active", active);
                item.setAttribute("aria-selected", active ? "true" : "false");
            });
            panels.forEach(panel => panel.classList.toggle("is-active", panel.getAttribute("data-tab-panel") === target));
            const url = new URL(location.href);
            url.searchParams.set("Tab", target);
            history.replaceState(null, "", url);
        }));

        document.querySelectorAll("[data-dialog-open]").forEach(button => button.addEventListener("click", () => {
            document.querySelector(button.getAttribute("data-dialog-open"))?.showModal();
        }));
        document.querySelectorAll("[data-submit-on-change]").forEach(input => input.addEventListener("change", () => {
            input.form?.requestSubmit();
        }));
        document.querySelectorAll("dialog").forEach(dialog => {
            dialog.querySelectorAll("[data-dialog-close]").forEach(close => close.addEventListener("click", () => dialog.close()));
            // A click on the backdrop closes it.
            dialog.addEventListener("click", event => { if (event.target === dialog) dialog.close(); });
            if (dialog.hasAttribute("data-open-on-load")) dialog.showModal();
        });

        document.querySelectorAll("input[type=file][data-file-label]").forEach(input => input.addEventListener("change", () => {
            const label = input.closest(".pm-file-drop")?.querySelector("[data-file-name]");
            if (label) label.textContent = input.files?.[0]?.name || label.dataset.empty || label.textContent;
            input.closest(".pm-file-drop")?.classList.toggle("has-file", !!input.files?.length);
        }));
    }

    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", bind, { once: true });
    else bind();
})();
