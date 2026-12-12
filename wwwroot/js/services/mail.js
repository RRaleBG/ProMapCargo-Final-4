// Unread mail on every page: the number next to "Mail" in the menu, plus a short notice when new
// mail arrives (not on the Mail page, which refreshes its list instead). Data: api/mail/unread;
// live: NavigationHub "mailUnread" { count } sent to the user:{id} group after each sync.
// The tab title stays with messages.js (Poruke).
(() => {
    "use strict";
    const root = (window.ProMapCargo = window.ProMapCargo || {});
    const onMailPage = location.pathname.toLowerCase().startsWith("/mail");
    let count = 0;

    function render(value) {
        count = Math.max(0, Number(value) || 0);
        document.querySelectorAll("[data-mail-count]").forEach((el) => {
            el.textContent = count > 99 ? "99+" : String(count);
            el.hidden = count === 0;
            el.setAttribute("aria-label", `${count} nepročitanih mailova`);
        });
    }

    async function refresh() {
        try {
            const response = await fetch("/api/mail/unread", { headers: { Accept: "application/json" }, credentials: "same-origin" });
            if (!response.ok) return null;
            const data = await response.json();
            render(data.count);
            return data;
        } catch {
            return null;
        }
    }

    function connect() {
        if (!window.signalR) return;
        const connection = new signalR.HubConnectionBuilder()
            .withUrl("/hubs/navigation-telemetry")
            .withAutomaticReconnect()
            .configureLogging(signalR.LogLevel.Warning)
            .build();
        connection.on("mailUnread", (data) => {
            const next = Math.max(0, Number(data?.count) || 0);
            const more = next > count;
            render(next);
            if (onMailPage) {
                document.dispatchEvent(new CustomEvent("promap:mail-unread-changed", { detail: { count: next } }));
            } else if (more) {
                root.toast?.show?.("Novi mail", "info");
            }
        });
        connection.onreconnected(() => refresh());
        connection.start().catch(() => {});
    }

    // The Mail page asks for a new total after it reads, moves or deletes a mail.
    document.addEventListener("promap:mail-refresh", () => refresh());
    root.mail = { refresh, render };

    refresh().then((data) => {
        if (!data) return;
        if (document.readyState === "complete") connect(); else window.addEventListener("load", connect);
    });
})();
