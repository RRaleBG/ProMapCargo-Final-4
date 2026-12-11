// Offers the ProMap Cargo Android app (the APK published on this server, api/mobile/app/*)
// in a popup: on an Android phone "Preuzmi i instaliraj" downloads it directly, on a computer
// the popup says which address to open on the phone. Not shown inside the app itself,
// on iPhone/iPad (no APK there) or when the server has no published version.
// "Ne sada" asks again after 14 days, "Ne pitaj ponovo" never (per browser).
// Anywhere: an element with [data-app-install] opens the popup on click.
(() => {
    "use strict";
    const root = window.ProMapCargo = window.ProMapCargo || {};
    const storageKey = "pm.appInstall.until";
    const snoozeDays = 14;
    const ua = navigator.userAgent || "";
    const isAndroid = /Android/i.test(ua);
    const isIos = /iPhone|iPad|iPod/i.test(ua) || (navigator.platform === "MacIntel" && navigator.maxTouchPoints > 1);
    const insideApp = /;\s*wv\)/.test(ua)
        || new URLSearchParams(location.search).get("embedded") === "1"
        || document.body?.classList.contains("pm-embedded-mobile-shell")
        || typeof window.proMapMobile !== "undefined";

    let release = null;
    let host = null;
    let lastFocus = null;

    const icon = {
        phone: '<svg viewBox="0 0 24 24" aria-hidden="true"><rect x="6" y="2" width="12" height="20" rx="2.5"/><path d="M11 18h2"/></svg>',
        download: '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 3v12"/><path d="m7 10 5 5 5-5"/><path d="M5 21h14"/></svg>',
        close: '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M18 6 6 18"/><path d="m6 6 12 12"/></svg>',
        shield: '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z"/><path d="m9 12 2 2 4-4"/></svg>',
    };

    const escapeHtml = value => String(value ?? "").replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[c]);

    function snoozed() {
        try {
            const until = Number(localStorage.getItem(storageKey) || 0);
            return until === -1 || until > Date.now();
        } catch {
            return false;
        }
    }

    function remember(never) {
        try {
            localStorage.setItem(storageKey, never ? "-1" : String(Date.now() + snoozeDays * 86400000));
        } catch {
            // Private mode: the popup simply comes back next time.
        }
    }

    async function loadRelease() {
        if (release) return release;
        try {
            const response = await fetch("/api/mobile/app/latest", { headers: { Accept: "application/json" }, credentials: "same-origin" });
            if (!response.ok) return null;
            release = await response.json();
            return release;
        } catch {
            return null;
        }
    }

    function sizeText(bytes) {
        return bytes > 0 ? `${(bytes / 1048576).toLocaleString("sr-Latn-RS", { maximumFractionDigits: 1 })} MB` : "";
    }

    function build(info) {
        const apkUrl = new URL(info.downloadPath || "api/mobile/app/apk", location.origin + "/").href;
        const pageUrl = location.origin;
        const version = [info.versionName ? `Verzija ${info.versionName}` : "", sizeText(info.sizeBytes)].filter(Boolean).join(" · ");
        const notes = info.notes ? `<p class="pm-app-install-notes"><strong>Novo:</strong> ${escapeHtml(info.notes)}</p>` : "";

        const steps = isAndroid
            ? `<ol class="pm-app-install-steps">
                    <li><span>1</span><div><strong>Preuzmite aplikaciju</strong><small>Dugme ispod preuzima instalacioni fajl (APK).</small></div></li>
                    <li><span>2</span><div><strong>Otvorite preuzeti fajl</strong><small>Iz obaveštenja ili iz foldera „Preuzimanja“.</small></div></li>
                    <li><span>3</span><div><strong>Dozvolite instalaciju</strong><small>Ako telefon pita: „Podešavanja“ → „Dozvoli iz ovog izvora“, pa nazad.</small></div></li>
                    <li><span>4</span><div><strong>Instalirajte i prijavite se</strong><small>Istim nalogom kojim se prijavljujete ovde.</small></div></li>
               </ol>`
            : `<ol class="pm-app-install-steps">
                    <li><span>1</span><div><strong>Na Android telefonu otvorite</strong><small class="pm-app-install-url">${escapeHtml(pageUrl)}</small></div></li>
                    <li><span>2</span><div><strong>Dodirnite „Preuzmi i instaliraj“</strong><small>Ova poruka se pojavljuje i na telefonu.</small></div></li>
                    <li><span>3</span><div><strong>Dozvolite instalaciju i prijavite se</strong><small>Istim nalogom kojim se prijavljujete ovde.</small></div></li>
               </ol>`;

        const primary = isAndroid
            ? `<a class="pm-btn pm-btn-primary pm-app-install-download" href="${escapeHtml(apkUrl)}" download="promap-cargo.apk" data-app-install-download>${icon.download}<span>Preuzmi i instaliraj</span></a>`
            : `<button type="button" class="pm-btn pm-btn-primary" data-app-install-copy>${icon.phone}<span>Kopiraj adresu za telefon</span></button>`;

        const wrapper = document.createElement("div");
        wrapper.className = "pm-app-install";
        wrapper.hidden = true;
        wrapper.innerHTML = `
            <div class="pm-app-install-backdrop" data-app-install-dismiss></div>
            <section class="pm-app-install-dialog" role="dialog" aria-modal="true" aria-labelledby="pm-app-install-title" aria-describedby="pm-app-install-lead">
                <button type="button" class="pm-app-install-close" data-app-install-dismiss aria-label="Zatvori">${icon.close}</button>
                <header class="pm-app-install-header">
                    <div class="pm-app-install-badge">${icon.phone}</div>
                    <div>
                        <div class="pm-eyebrow">Mobilna aplikacija · Android</div>
                        <h2 id="pm-app-install-title">ProMap Cargo na vašem telefonu</h2>
                        ${version ? `<div class="pm-app-install-version">${escapeHtml(version)}</div>` : ""}
                    </div>
                </header>
                <p id="pm-app-install-lead" class="pm-app-install-lead">
                    Navigacija za kamione bez interneta, ture, troškovi, poruke sa dispečingom i GPS praćenje.
                    ${isAndroid ? "Instalirajte aplikaciju direktno sa ovog servera." : "Aplikacija se instalira na Android telefon."}
                </p>
                ${steps}
                ${notes}
                <p class="pm-app-install-trust">${icon.shield}<span>Fajl je potpisan ključem firme i dolazi samo sa ovog servera; aplikacija se kasnije sama ažurira.</span></p>
                <footer class="pm-app-install-actions">
                    <label class="pm-app-install-never"><input type="checkbox" data-app-install-never /> <span>Ne pitaj ponovo</span></label>
                    <div class="pm-app-install-buttons">
                        <button type="button" class="pm-btn pm-btn-ghost" data-app-install-dismiss>Ne sada</button>
                        ${primary}
                    </div>
                </footer>
            </section>`;

        wrapper.addEventListener("click", event => {
            if (event.target.closest("[data-app-install-dismiss]")) {
                event.preventDefault();
                close(true);
                return;
            }
            if (event.target.closest("[data-app-install-download]")) {
                // The download starts by itself; the popup stays closed for good on this phone.
                remember(true);
                window.setTimeout(() => close(false), 400);
                window.ProMapCargo?.toast?.info?.("Preuzimanje je počelo. Otvorite fajl kada se završi i potvrdite instalaciju.");
                return;
            }
            if (event.target.closest("[data-app-install-copy]")) {
                event.preventDefault();
                navigator.clipboard?.writeText(pageUrl).then(
                    () => window.ProMapCargo?.toast?.success?.("Adresa je kopirana. Otvorite je u pregledaču na Android telefonu."),
                    () => window.ProMapCargo?.toast?.info?.(`Na telefonu otvorite: ${pageUrl}`));
            }
        });
        wrapper.addEventListener("keydown", event => {
            if (event.key === "Escape") {
                event.stopPropagation();
                close(true);
            } else if (event.key === "Tab") {
                trapFocus(event);
            }
        });
        return wrapper;
    }

    function trapFocus(event) {
        const focusable = [...host.querySelectorAll("a[href], button, input")].filter(el => !el.disabled && el.offsetParent !== null);
        if (!focusable.length) return;
        const first = focusable[0];
        const last = focusable[focusable.length - 1];
        if (event.shiftKey && document.activeElement === first) { event.preventDefault(); last.focus(); }
        else if (!event.shiftKey && document.activeElement === last) { event.preventDefault(); first.focus(); }
    }

    function show() {
        lastFocus = document.activeElement;
        host.hidden = false;
        document.body.classList.add("has-modal");
        requestAnimationFrame(() => {
            host.classList.add("is-open");
            // Without scrolling: the dialog opens at its top (title and steps), not at the buttons.
            host.querySelector(".pm-app-install-actions .pm-btn-primary")?.focus({ preventScroll: true });
            const dialog = host.querySelector(".pm-app-install-dialog");
            if (dialog) dialog.scrollTop = 0;
        });
    }

    function close(dismissed) {
        if (!host || host.hidden) return;
        if (dismissed) remember(host.querySelector("[data-app-install-never]")?.checked === true);
        host.classList.remove("is-open");
        document.body.classList.remove("has-modal");
        window.setTimeout(() => { if (host) host.hidden = true; }, 200);
        lastFocus?.focus?.();
    }

    async function open() {
        if (isIos || insideApp) return false;
        const info = await loadRelease();
        if (!info) {
            window.ProMapCargo?.toast?.warning?.("Server trenutno nema objavljenu Android aplikaciju.");
            return false;
        }
        if (!host) {
            host = build(info);
            document.body.appendChild(host);
        }
        show();
        return true;
    }

    async function offer() {
        if (isIos || insideApp || snoozed()) return;
        // Not over another open dialog or right on page load: give the page a moment first.
        await new Promise(resolve => window.setTimeout(resolve, 1500));
        if (document.querySelector("dialog[open], .open[role=dialog], [aria-modal=true]:not([hidden])")) return;
        const info = await loadRelease();
        if (!info || snoozed()) return;
        if (!host) {
            host = build(info);
            document.body.appendChild(host);
        }
        show();
    }

    document.addEventListener("click", event => {
        const trigger = event.target.closest("[data-app-install]");
        if (!trigger) return;
        event.preventDefault();
        open();
    });

    root.appInstall = { open, close: () => close(false) };

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", offer, { once: true });
    } else {
        offer();
    }
})();
