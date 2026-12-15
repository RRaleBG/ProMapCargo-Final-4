// Poruke: private messages with everyone in the company (as in the app). The server renders
// the contact list and the conversation (Pages/Messages); this script opens another
// conversation (?handler=Conversation), sends (handler Send, with a picture, video or PDF:
// picked, dropped or pasted, with upload progress), shows pictures, videos and PDFs in the
// preview window and, when SignalR says a message arrived or was read, reloads the
// conversation and the list. Search in the list: js/core/live-search.js.
(function ($) {
    "use strict";

    const $root = $('[data-module="messages"]');
    if (!$root.length) return;

    const toast = window.ProMapCargo?.toast;
    const MAX_FILE = 10 * 1024 * 1024;
    const MAX_VIDEO = 50 * 1024 * 1024;

    let current = $root.attr("data-selected") || "";
    let loading = null;
    let pending = null;      // the file chosen for the next message
    let pendingUrl = null;   // its object URL (thumbnail), freed when it goes

    const $id = id => document.getElementById(id);
    // Phone width: the list or the conversation, one at a time (promap-v2.css "Poruke").
    const narrow = () => window.matchMedia("(max-width: 860px)").matches;

    function scrollDown() {
        const box = $id("chatMessages");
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

    // The conversation came in again: the typed text and the chosen file stay.
    function showConversation(html, keepFocus) {
        const draft = $("#chatText").val();
        $("#chatConversation").html(html);
        if (draft) $("#chatText").val(draft);
        if (pending) showPending(pending);
        autosize();
        scrollDown();
        if (!keepFocus) $("#chatText").trigger("focus");
        // Pictures load after the HTML: keep the newest message in view.
        $("#chatMessages img, #chatMessages video").one("load loadedmetadata", scrollDown);
    }

    function open(user, keepFocus) {
        if (!user) return;
        if (user !== current) clearPending();
        current = user;
        $root.addClass("pm-chat-is-open");
        if (narrow()) window.scrollTo(0, 0);
        $root.find(".pm-chat-thread[data-user]").each(function () {
            $(this).toggleClass("active", $(this).attr("data-user") === user);
        });
        history.replaceState(null, "", `/messages?user=${encodeURIComponent(user)}`);
        loading?.abort();
        loading = $.get("/messages", { handler: "Conversation", user })
            .done(html => {
                showConversation(html, keepFocus);
                loadContacts();
            })
            .fail((xhr, status) => {
                if (status !== "abort") toast?.error?.("Razgovor nije učitan.");
            });
    }

    // A contact: open in place (the link works without script too).
    $root.on("click", ".pm-chat-thread[data-user]", function (event) {
        event.preventDefault();
        open($(this).attr("data-user"));
    });

    // Phone width: back from the conversation to the list.
    $root.on("click", "[data-chat-back]", function (event) {
        event.preventDefault();
        $root.removeClass("pm-chat-is-open");
    });

    // ---- The file of the next message -------------------------------------------------

    function kindOf(file) {
        const type = (file.type || "").toLowerCase();
        if (type.startsWith("image/")) return "image";
        if (type.startsWith("video/")) return "video";
        if (type === "application/pdf" || /\.pdf$/i.test(file.name)) return "pdf";
        return "";
    }

    function sizeText(bytes) {
        return bytes >= 1024 * 1024 ? `${(bytes / 1048576).toFixed(1).replace(".", ",")} MB` : `${Math.max(1, Math.round(bytes / 1024))} KB`;
    }

    // Refused here already what the server refuses (type and size), with the reason.
    function accept(file) {
        const kind = kindOf(file);
        if (!kind) {
            toast?.warning?.("Možete poslati fotografiju, video ili PDF.");
            return false;
        }
        if (/\.(heic|heif)$/i.test(file.name)) {
            toast?.warning?.("HEIC slike (iPhone) nisu podržane. Sačuvajte sliku kao JPG pa pokušajte ponovo.");
            return false;
        }
        const limit = kind === "video" ? MAX_VIDEO : MAX_FILE;
        if (file.size > limit) {
            toast?.warning?.(kind === "video" ? "Video može imati najviše 50 MB." : "Fajl može imati najviše 10 MB.");
            return false;
        }
        return true;
    }

    function showPending(file) {
        const kind = kindOf(file);
        const $thumb = $("#chatPendingThumb").empty().attr("data-kind", kind);
        if (pendingUrl) URL.revokeObjectURL(pendingUrl);
        pendingUrl = null;
        if (kind === "image" || kind === "video") {
            pendingUrl = URL.createObjectURL(file);
            $thumb.append(kind === "image"
                ? $("<img>", { src: pendingUrl, alt: "" })
                : $("<video>", { src: pendingUrl, muted: true, preload: "metadata" }));
        } else {
            $thumb.append($("<i>", { "data-lucide": "file-text", "aria-hidden": "true" }));
        }
        $("#chatPendingName").text(file.name);
        $("#chatPendingInfo").text(`${kind === "pdf" ? "PDF" : kind === "video" ? "Video" : "Fotografija"} · ${sizeText(file.size)}`);
        $("#chatPending").prop("hidden", false);
        $("#chatSend").prop("disabled", false);
    }

    function choose(file) {
        if (!file || !current || !accept(file)) return;
        pending = file;
        showPending(file);
        $("#chatText").trigger("focus");
    }

    function clearPending() {
        pending = null;
        if (pendingUrl) URL.revokeObjectURL(pendingUrl);
        pendingUrl = null;
        $("#chatPending").prop("hidden", true);
        const input = $id("chatFile");
        if (input) input.value = "";
    }

    $root.on("click", "#chatAttach", () => $id("chatFile")?.click());
    $root.on("change", "#chatFile", function () { choose(this.files?.[0]); });
    $root.on("click", "#chatPendingRemove", () => { clearPending(); $("#chatText").trigger("focus"); });

    // Dropped on the conversation, or a picture pasted into the text field.
    $root.on("dragover", "#chatConversation", function (event) {
        if (!current || !event.originalEvent.dataTransfer?.types?.includes("Files")) return;
        event.preventDefault();
        $(this).addClass("is-dropping");
    });
    $root.on("dragleave drop", "#chatConversation", function (event) {
        if (event.type === "dragleave" && this.contains(event.originalEvent.relatedTarget)) return;
        $(this).removeClass("is-dropping");
    });
    $root.on("drop", "#chatConversation", function (event) {
        const file = event.originalEvent.dataTransfer?.files?.[0];
        if (!file) return;
        event.preventDefault();
        choose(file);
    });
    $root.on("paste", "#chatText", function (event) {
        const item = [...(event.originalEvent.clipboardData?.items || [])].find(x => x.kind === "file");
        const file = item?.getAsFile();
        if (!file) return;
        event.preventDefault();
        choose(file.name && file.name !== "image.png" ? file : new File([file], `slika-${Date.now()}.png`, { type: file.type }));
    });

    // ---- Writing and sending ------------------------------------------------------------

    function autosize() {
        const text = $id("chatText");
        if (!text) return;
        text.style.height = "auto";
        text.style.height = `${Math.min(text.scrollHeight, 160)}px`;
    }

    $root.on("input", "#chatText", autosize);

    // Enter sends, Shift+Enter is a new line.
    $root.on("keydown", "#chatText", function (event) {
        if (event.key === "Enter" && !event.shiftKey && !event.isComposing) {
            event.preventDefault();
            $("#chatForm").trigger("submit");
        }
    });

    function progress(percent) {
        const $bar = $("#chatProgress");
        $bar.prop("hidden", percent === null);
        $bar.children("span").css("width", `${percent ?? 0}%`);
    }

    // The form with the antiforgery token, the text and the chosen file; the upload shows its progress.
    $root.on("submit", "#chatForm", function (event) {
        event.preventDefault();
        const form = this;
        const text = String($("#chatText").val() || "").trim();
        if (!text && !pending) return;

        const data = new FormData(form);
        data.delete("file");
        if (pending) data.append("file", pending, pending.name);

        const $send = $("#chatSend").prop("disabled", true);
        const request = new XMLHttpRequest();
        request.open("POST", form.action);
        request.setRequestHeader("X-Requested-With", "XMLHttpRequest");
        if (pending) {
            progress(0);
            request.upload.addEventListener("progress", e => { if (e.lengthComputable) progress(Math.round(100 * e.loaded / e.total)); });
        }
        request.addEventListener("load", () => {
            progress(null);
            $send.prop("disabled", false);
            if (request.status >= 200 && request.status < 300) {
                $("#chatText").val("");
                clearPending();
                showConversation(request.responseText);
                loadContacts();
                return;
            }
            let message = request.status === 413 ? "Fajl je prevelik." : "Poruka nije poslata.";
            try { message = JSON.parse(request.responseText).message || message; } catch { /* not JSON */ }
            toast?.error?.(message);
        });
        request.addEventListener("error", () => {
            progress(null);
            $send.prop("disabled", false);
            toast?.error?.("Poruka nije poslata. Proverite vezu.");
        });
        request.send(data);
    });

    // ---- Preview of a picture, video or PDF ---------------------------------------------

    const dialog = $id("chatPreview");

    function preview(kind, src, name, download) {
        if (!dialog) return;
        const body = $id("chatPreviewBody");
        body.replaceChildren();
        body.dataset.kind = kind;
        let element;
        if (kind === "image") {
            element = Object.assign(document.createElement("img"), { src, alt: name });
        } else if (kind === "video") {
            element = Object.assign(document.createElement("video"), { src, controls: true, autoplay: true, playsInline: true });
        } else {
            element = Object.assign(document.createElement("iframe"), { src, title: name });
        }
        body.append(element);
        $id("chatPreviewTitle").textContent = name || "Pregled";
        $id("chatPreviewDownload").href = download || src;
        $id("chatPreviewOpen").href = src;
        if (typeof dialog.showModal === "function") dialog.showModal(); else window.open(src, "_blank", "noopener");
    }

    function closePreview() {
        dialog?.querySelector("video")?.pause();
        $id("chatPreviewBody")?.replaceChildren();
        if (dialog?.open) dialog.close();
    }

    $root.on("click", "[data-preview]", function (event) {
        event.preventDefault();
        preview(this.dataset.preview, this.dataset.src, this.dataset.name, this.dataset.download);
    });
    $id("chatPreviewClose")?.addEventListener("click", closePreview);
    dialog?.addEventListener("close", () => { dialog.querySelector("video")?.pause(); $id("chatPreviewBody")?.replaceChildren(); });
    // A click on the dark area around the content closes it.
    dialog?.addEventListener("click", event => { if (event.target === dialog) closePreview(); });

    // ---- Live -----------------------------------------------------------------------------

    // A new message or "pročitano" for this account (NavigationHub joins user:{id} on connect).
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
        // withAutomaticReconnect only applies after the first successful connection.
        // A temporary outage during page load must not leave chat permanently offline.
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
                    loadContacts();
                    if (current) open(current, true);
                } catch {
                    retryDelay = Math.min(retryDelay * 2, 30000);
                    scheduleStart();
                }
            }, retryDelay);
        };
        connection.onreconnected(() => {
            retryDelay = 2000;
            loadContacts();
            if (current) open(current, true);
        });
        connection.onclose(() => scheduleStart());
        connection.start().catch(() => {
            retryDelay = 2000;
            scheduleStart();
        });
    }

    autosize();
    scrollDown();
    if (current && narrow()) window.scrollTo(0, 0);
    $("#chatMessages img, #chatMessages video").one("load loadedmetadata", scrollDown);
    reportUnread();
    if (document.readyState === "complete") connect(); else window.addEventListener("load", connect);
})(window.jQuery);
