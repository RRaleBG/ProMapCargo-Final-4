// Poruke: private messages with everyone in the company (as in the app). The server renders
// the contact list and the conversation (Pages/Messages); this script opens another
// conversation (?handler=Conversation), sends (handler Send, with a photo or PDF) and, when
// SignalR says a message arrived or was read, reloads the conversation and the list.
// Search in the list: js/core/live-search.js.
(function ($) {
    "use strict";

    const $root = $('[data-module="messages"]');
    if (!$root.length) return;

    let current = $root.attr("data-selected") || "";
    let loading = null;

    function scrollDown() {
        const box = document.getElementById("chatMessages");
        if (box) box.scrollTop = box.scrollHeight;
    }

    function reportUnread() {
        const count = Number($("#chatThreadsSummary").attr("data-unread")) || 0;
        document.dispatchEvent(new CustomEvent("promap:messages-unread", { detail: { count } }));
    }

    function loadContacts() {
        return $.get("/messages", { handler: "Contacts", user: current || undefined }).done(html => {
            $("#chatContacts").html(html);
            $root.find("[data-live-list]").trigger("live:refresh");
            reportUnread();
        });
    }

    function open(user, keepFocus) {
        if (!user) return;
        current = user;
        $root.find(".pm-chat-thread[data-user]").each(function () {
            $(this).toggleClass("active", $(this).attr("data-user") === user);
        });
        history.replaceState(null, "", `/messages?user=${encodeURIComponent(user)}`);
        loading?.abort();
        loading = $.get("/messages", { handler: "Conversation", user })
            .done(html => {
                $("#chatConversation").html(html);
                scrollDown();
                if (!keepFocus) $("#chatText").trigger("focus");
                loadContacts();
            })
            .fail((xhr, status) => {
                if (status !== "abort") window.ProMapCargo?.toast?.error?.("Razgovor nije učitan.");
            });
    }

    // A contact: open in place (the link works without script too).
    $root.on("click", ".pm-chat-thread[data-user]", function (event) {
        event.preventDefault();
        open($(this).attr("data-user"));
    });

    // Sending: the form with the antiforgery token, text and an optional file.
    $root.on("submit", "#chatForm", function (event) {
        event.preventDefault();
        const form = this;
        const data = new FormData(form);
        const hasText = String(data.get("text") || "").trim().length > 0;
        const file = data.get("file");
        if (!hasText && !(file && file.size > 0)) return;
        const $send = $("#chatSend").prop("disabled", true);
        $.ajax({
            url: form.action,
            method: "POST",
            data,
            processData: false,
            contentType: false,
            headers: { "X-Requested-With": "XMLHttpRequest" },
        })
            .done(html => {
                $("#chatConversation").html(html);
                scrollDown();
                $("#chatText").trigger("focus");
                loadContacts();
            })
            .fail(xhr => window.ProMapCargo?.toast?.error?.(xhr.responseJSON?.message || "Poruka nije poslata."))
            .always(() => $send.prop("disabled", false));
    });

    // Picking a file shows its name in the field, so it is clear what will be sent.
    $root.on("change", '#chatForm input[type="file"]', function () {
        const name = this.files?.[0]?.name;
        if (name && !$("#chatText").val()) $("#chatText").attr("placeholder", `Prilog: ${name}`);
    });

    // Live: a new message or "pročitano" for this account (NavigationHub joins user:{id} on connect).
    function connect() {
        if (!window.signalR) return;
        const connection = new signalR.HubConnectionBuilder()
            .withUrl("/hubs/navigation-telemetry")
            .withAutomaticReconnect()
            .configureLogging(signalR.LogLevel.Warning)
            .build();
        connection.on("userMessage", message => {
            const other = message.senderUserId === current || message.recipientUserId === current;
            if (current && other) open(current, true); else loadContacts();
        });
        connection.on("userMessagesRead", () => { if (current) open(current, true); });
        connection.onreconnected(() => { loadContacts(); if (current) open(current, true); });
        connection.start().catch(() => { });
    }

    scrollDown();
    reportUnread();
    if (document.readyState === "complete") connect(); else window.addEventListener("load", connect);
})(window.jQuery);
