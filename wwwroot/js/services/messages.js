// Unread private messages on every page (the same "Poruke" as in the app): the number next to
// "Poruke" in the menu and in the tab title, plus a short notice when a new message comes (not
// on the Poruke page, which shows it in the conversation). Data: api/messages/unread;
// live: NavigationHub "userMessage" (every account joins its own user:{id} group).
(() => {
    "use strict";
    const root = (window.ProMapCargo = window.ProMapCargo || {});
    const baseTitle = document.title.replace(/^\(\d+\)\s*/, "");
    const onMessagesPage = location.pathname.toLowerCase().startsWith("/messages");
    let count = 0;

    function render(value) {
        count = Math.max(0, Number(value) || 0);
        document.querySelectorAll("[data-message-count]").forEach((el) => {
            el.textContent = count > 99 ? "99+" : String(count);
            el.hidden = count === 0;
            el.setAttribute("aria-label", `${count} nepročitanih poruka`);
        });
        document.title = count > 0 ? `(${count}) ${baseTitle}` : baseTitle;
    }

    async function refresh() {
        try {
            const response = await fetch("/api/messages/unread", { headers: { Accept: "application/json" }, credentials: "same-origin" });
            if (!response.ok) return null;
            const data = await response.json();
            render(data.count);
            return data;
        } catch {
            return null;
        }
    }

    function notify(message) {
        const who = message.senderName || "Poruka";
        const text = message.text.length > 90 ? `${message.text.slice(0, 90)}…` : message.text;
        root.toast?.show?.(`Nova poruka · ${who}: ${text}`, "info");
    }

    function connect() {
        if (!window.signalR) return;
        const connection = new signalR.HubConnectionBuilder()
            .withUrl("/hubs/navigation-telemetry")
            .withAutomaticReconnect()
            .configureLogging(signalR.LogLevel.Warning)
            .build();
        connection.on("userMessage", (message) => {
            // Only messages to this account (not the copy of one it sent from another device).
            if (!message || message.recipientUserId !== myId) return;
            // The Poruke page marks the open conversation as read and reports its own total.
            if (!onMessagesPage) {
                render(count + 1);
                notify(message);
            }
        });
        // Automatic reconnect handles an established connection, not a failed first start.
        // Retry initial/terminal failures too; otherwise messages silently stop until reload.
        let retryDelay = 2000;
        let retryTimer = null;
        const scheduleStart = () => {
            if (retryTimer !== null) return;
            retryTimer = window.setTimeout(async () => {
                retryTimer = null;
                if (connection.state !== signalR.HubConnectionState.Disconnected) return;
                try {
                    await connection.start();
                    retryDelay = 2000;
                } catch {
                    retryDelay = Math.min(retryDelay * 2, 30000);
                    scheduleStart();
                }
            }, retryDelay);
        };
        connection.onreconnected(async () => {
            retryDelay = 2000;
            await refresh();
        });
        connection.onclose(() => scheduleStart());
        connection.start().catch(() => {
            retryDelay = 2000;
            scheduleStart();
        });
    }

    // The Poruke page tells the total after it opens or reads a conversation.
    document.addEventListener("promap:messages-unread", (event) => render(event.detail?.count));
    root.messages = { refresh, render };

    // The Poruke page has its own connection (it reloads the conversation).
    const myId = document.body?.dataset.userId || "";
    refresh().then(() => {
        if (onMessagesPage || !myId) return;
        if (document.readyState === "complete") connect(); else window.addEventListener("load", connect);
    });
})();
