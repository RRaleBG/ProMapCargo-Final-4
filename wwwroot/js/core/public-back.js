// "Nazad" on the public pages without the app's layout (/licenca, /privatnost,
// Pages/Shared/_PublicBack.cshtml): back to the page the visitor came from on this site,
// otherwise the link's own address (the home page) opens.
(() => {
    "use strict";
    document.addEventListener("click", event => {
        const link = event.target.closest?.("[data-public-back]");
        if (!link) return;
        try {
            if (document.referrer && new URL(document.referrer).origin === location.origin && history.length > 1) {
                event.preventDefault();
                history.back();
            }
        } catch {
            // A referrer that is not a URL: the link opens the home page.
        }
    });
})();
