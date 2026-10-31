// Sends the page's antiforgery token (meta promap-csrf, written by _Layout) with every
// same-origin POST/PUT/PATCH/DELETE made by fetch, so the cookie-authenticated API can tell
// the page's own calls from a forged request of another site (ApiAntiforgeryFilter).
(() => {
    "use strict";
    const token = document.querySelector('meta[name="promap-csrf"]')?.content;
    if (!token || !window.fetch) return;

    const safe = new Set(["GET", "HEAD", "OPTIONS"]);
    const nativeFetch = window.fetch.bind(window);

    window.fetch = (input, init = {}) => {
        const method = (init.method || (input instanceof Request ? input.method : "GET")).toUpperCase();
        const url = new URL(input instanceof Request ? input.url : String(input), location.href);

        if (!safe.has(method) && url.origin === location.origin) {
            const headers = new Headers(init.headers || (input instanceof Request ? input.headers : undefined));
            headers.set("X-CSRF-TOKEN", token);
            init = { ...init, headers };
        }

        return nativeFetch(input, init);
    };
})();
