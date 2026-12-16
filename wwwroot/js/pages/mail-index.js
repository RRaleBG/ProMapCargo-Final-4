// Mail page (/mail): folders of all accounts on the left, the list in the middle, the reader on
// the right (on a phone one column at a time). Data from api/mail; the body comes from its own
// endpoint into a sandboxed iframe (no scripts, its own CSP), remote images only on request.
// Not related to Poruke (the company chat).
(() => {
    "use strict";

    const app = document.querySelector("[data-mailbox]");
    if (!app) {
        return;
    }

    const root = window.ProMapCargo || {};
    const http = root.http;
    const toast = (message, type) => root.toast?.show?.(message, type || "info");

    const FOLDERS = [
        ["inbox", "Primljeno", "inbox"],
        ["sent", "Poslato", "send"],
        ["drafts", "Nacrti", "file-pen"],
        ["archive", "Arhiva", "archive"],
        ["trash", "Otpad", "trash-2"],
    ];
    const FOLDER_NAMES = Object.fromEntries(FOLDERS.map(([kind, name]) => [kind, name]));

    const nav = app.querySelector("[data-mail-folders]");
    const list = app.querySelector("[data-mail-items]");
    const listTitle = app.querySelector("[data-mail-list-title]");
    const more = app.querySelector("[data-mail-more]");
    const reader = app.querySelector("[data-mail-reader]");
    const search = app.querySelector("[data-mail-search]");
    const unreadToggle = app.querySelector("[data-mail-unread]");

    const state = { accounts: [], account: null, folder: "inbox", q: "", unread: false, page: 1, items: [], openId: null };

    const el = (tag, attrs = {}, ...children) => {
        const node = document.createElement(tag);
        for (const [key, value] of Object.entries(attrs)) {
            if (value === false || value === null || value === undefined) continue;
            if (key === "class") node.className = value;
            else if (key === "text") node.textContent = value;
            else if (key.startsWith("on")) node.addEventListener(key.slice(2), value);
            else node.setAttribute(key, value === true ? "" : value);
        }
        for (const child of children.flat()) {
            if (child !== null && child !== undefined && child !== false) node.append(child);
        }
        return node;
    };
    const icon = name => el("i", { "data-lucide": name, "aria-hidden": "true" });

    function shortDate(value) {
        const d = new Date(value);
        const now = new Date();
        if (d.toDateString() === now.toDateString()) {
            return d.toLocaleTimeString("sr-Latn-RS", { hour: "2-digit", minute: "2-digit" });
        }
        return d.toLocaleDateString("sr-Latn-RS", { day: "numeric", month: "short", year: d.getFullYear() === now.getFullYear() ? undefined : "numeric" });
    }
    const longDate = value => new Date(value).toLocaleString("sr-Latn-RS", { dateStyle: "medium", timeStyle: "short" });
    const size = bytes => bytes >= 1048576 ? `${(bytes / 1048576).toFixed(1)} MB` : `${Math.max(1, Math.round(bytes / 1024))} KB`;

    function unreadChanged() {
        document.dispatchEvent(new CustomEvent("promap:mail-refresh"));
    }

    // ── Folders ──
    function folderCount(kind, account) {
        const accounts = account ? state.accounts.filter(a => a.id === account) : state.accounts;
        return accounts.reduce((sum, a) => sum + (a.folders.find(f => f.kind === kind)?.unread || 0), 0);
    }

    function folderButton(kind, label, iconName, account) {
        const active = state.folder === kind && state.account === account;
        const count = kind === "inbox" || kind === "drafts" ? folderCount(kind, account) : 0;
        return el("button", {
            type: "button",
            class: `pm-mailbox-folder${active ? " is-active" : ""}`,
            "aria-current": active ? "true" : false,
            onclick: () => select(account, kind),
        }, icon(iconName), el("span", { text: label }), count > 0 ? el("b", { text: String(count) }) : null);
    }

    function renderFolders() {
        const groups = [];
        if (state.accounts.length > 1) {
            groups.push(el("div", { class: "pm-mailbox-group" },
                el("p", { class: "pm-mailbox-group-title", text: "Svi nalozi" }),
                FOLDERS.map(([kind, label, iconName]) => folderButton(kind, label, iconName, null))));
        }
        for (const account of state.accounts) {
            const kinds = FOLDERS.filter(([kind]) => account.folders.some(f => f.kind === kind) || kind === "inbox");
            const status = account.paused
                ? el("small", { class: "pm-mailbox-account-error", text: "Zaustavljeno: proverite nalog u Moj nalog." })
                : account.lastError ? el("small", { class: "pm-mailbox-account-error", text: account.lastError })
                : !account.lastSyncAt ? el("small", { class: "pm-text-muted", text: "Prva sinhronizacija u toku…" })
                : null;
            groups.push(el("div", { class: "pm-mailbox-group" },
                el("p", { class: "pm-mailbox-group-title", title: account.address, text: account.displayName || account.address }),
                status,
                kinds.map(([kind, label, iconName]) => folderButton(kind, label, iconName, account.id))));
        }
        nav.replaceChildren(...groups);
    }

    async function loadAccounts() {
        try {
            state.accounts = await http.get("/api/mail/accounts");
            if (state.accounts.length === 1 && state.account === null) {
                state.account = state.accounts[0].id;
            }
            renderFolders();
        } catch (error) {
            toast(error.message, "danger");
        }
    }

    // ── List ──
    function listItem(item) {
        const sentFolder = state.folder === "sent" || state.folder === "drafts";
        const who = sentFolder ? `Za: ${item.to}` : (item.fromName || item.fromAddress);
        return el("button", {
            type: "button",
            role: "listitem",
            class: `pm-mailbox-item${item.seen ? "" : " is-unread"}${item.id === state.openId ? " is-active" : ""}`,
            "data-id": item.id,
            onclick: () => open(item.id),
        },
        el("span", { class: "pm-mailbox-item-top" },
            el("strong", { class: "pm-mailbox-item-from", text: who }),
            item.flagged ? icon("star") : null,
            item.hasAttachments ? icon("paperclip") : null,
            el("time", { datetime: item.date, text: shortDate(item.date) })),
        el("span", { class: "pm-mailbox-item-subject", text: item.subject || "(bez naslova)" }),
        el("span", { class: "pm-mailbox-item-snippet", text: item.snippet }),
        state.account === null && state.accounts.length > 1 ? el("small", { class: "pm-mailbox-item-account", text: item.accountAddress }) : null);
    }

    function renderList(total) {
        if (state.items.length === 0) {
            list.replaceChildren(el("p", { class: "pm-empty pm-mailbox-list-empty", text: state.q || state.unread ? "Nema mailova za ovu pretragu." : "Ovaj folder je prazan." }));
        } else {
            list.replaceChildren(...state.items.map(listItem));
        }
        more.hidden = state.items.length >= total;
        const account = state.accounts.find(a => a.id === state.account);
        listTitle.textContent = `${FOLDER_NAMES[state.folder]}${account ? ` · ${account.address}` : state.accounts.length > 1 ? " · svi nalozi" : ""} · ${total}`;
    }

    async function loadList(append = false) {
        const params = new URLSearchParams({ folder: state.folder, page: String(state.page) });
        if (state.account) params.set("account", state.account);
        if (state.q) params.set("q", state.q);
        if (state.unread) params.set("unread", "true");
        try {
            const result = await http.get(`/api/mail/messages?${params}`);
            state.items = append ? state.items.concat(result.items) : result.items;
            renderList(result.total);
        } catch (error) {
            toast(error.message, "danger");
        }
    }

    function select(account, folder) {
        state.account = account;
        state.folder = folder;
        state.page = 1;
        app.classList.remove("is-reading");
        renderFolders();
        loadList();
    }

    // ── Reader ──
    function actionButton(iconName, label, onclick, extra = "") {
        return el("button", { type: "button", class: `pm-icon-action ${extra}`, title: label, "aria-label": label, onclick }, icon(iconName));
    }

    function frame(id, images) {
        return el("iframe", {
            class: "pm-mailbox-frame",
            title: "Sadržaj maila",
            // No scripts, no same origin; links may open a new tab outside the sandbox.
            sandbox: "allow-popups allow-popups-to-escape-sandbox",
            referrerpolicy: "no-referrer",
            src: `/api/mail/messages/${id}/body${images ? "?images=true" : ""}`,
        });
    }

    function renderReader(view) {
        const attachments = view.attachments.filter(a => !a.contentId || !/^image\//.test(a.contentType));
        const imagesBar = view.hasRemoteImages
            ? el("div", { class: "pm-mailbox-images-bar" },
                icon("image-off"),
                el("span", { text: "Slike sa interneta su blokirane." }),
                el("button", {
                    type: "button", class: "pm-btn pm-btn-ghost pm-btn-sm", text: "Prikaži slike",
                    onclick: event => { reader.querySelector(".pm-mailbox-frame").replaceWith(frame(view.id, true)); event.target.closest(".pm-mailbox-images-bar").remove(); },
                }))
            : null;

        reader.replaceChildren(
            el("header", { class: "pm-mailbox-reader-head" },
                el("div", { class: "pm-mailbox-reader-tools" },
                    actionButton("arrow-left", "Nazad na listu", () => app.classList.remove("is-reading"), "pm-mailbox-back"),
                    actionButton("reply", "Odgovori", () => compose("reply", view)),
                    actionButton("reply-all", "Odgovori svima", () => compose("replyAll", view)),
                    actionButton("forward", "Prosledi", () => compose("forward", view)),
                    el("span", { class: "pm-mailbox-tools-space" }),
                    actionButton(view.flagged ? "star-off" : "star", view.flagged ? "Ukloni zvezdicu" : "Označi zvezdicom", () => setFlags(view, { flagged: !view.flagged })),
                    actionButton("mail", "Označi kao nepročitano", () => setFlags(view, { seen: false })),
                    view.folder !== "archive" ? actionButton("archive", "Arhiviraj", () => move(view, "archive")) : null,
                    view.folder !== "trash" ? actionButton("trash-2", "Obriši", () => move(view, "trash"), "pm-icon-action--danger") : null),
                el("h2", { class: "pm-mailbox-reader-subject", text: view.subject || "(bez naslova)" }),
                el("p", { class: "pm-mailbox-reader-meta" },
                    el("strong", { text: view.fromName || view.fromAddress }),
                    view.fromName ? el("span", { text: ` <${view.fromAddress}>` }) : null,
                    el("time", { datetime: view.date, text: longDate(view.date) })),
                el("p", { class: "pm-mailbox-reader-to", text: `Za: ${view.to}${view.cc ? ` · Cc: ${view.cc}` : ""}` }),
                attachments.length > 0
                    ? el("ul", { class: "pm-mailbox-attachments" }, attachments.map(a => el("li", {},
                        el("a", { href: `/api/mail/messages/${view.id}/attachments/${a.index}?download=true`, download: a.fileName },
                            icon("paperclip"), el("span", { text: a.fileName }), el("small", { text: size(a.size) })))))
                    : null,
                view.bodyError ? el("p", { class: "pm-mailbox-account-error", text: view.bodyError }) : null,
                imagesBar),
            frame(view.id, false));
    }

    async function open(id) {
        state.openId = id;
        list.querySelectorAll(".pm-mailbox-item").forEach(item => item.classList.toggle("is-active", item.dataset.id === id));
        app.classList.add("is-reading");
        reader.replaceChildren(el("p", { class: "pm-mailbox-reader-loading", text: "Učitavam mail…" }));
        try {
            const view = await http.get(`/api/mail/messages/${id}`, { timeoutMs: 45000 });
            renderReader(view);
            const item = state.items.find(x => x.id === id);
            if (item && !item.seen) {
                item.seen = true;
                list.querySelector(`[data-id="${id}"]`)?.classList.remove("is-unread");
                adjustUnread(view.accountId, view.folder, -1);
            }
        } catch (error) {
            reader.replaceChildren(el("p", { class: "pm-mailbox-account-error", text: error.message }));
        }
    }

    function adjustUnread(accountId, kind, delta) {
        const folder = state.accounts.find(a => a.id === accountId)?.folders.find(f => f.kind === kind);
        if (folder) {
            folder.unread = Math.max(0, folder.unread + delta);
            renderFolders();
        }
        unreadChanged();
    }

    async function setFlags(view, flags) {
        try {
            await http.post(`/api/mail/messages/${view.id}/flags`, flags);
            if ("flagged" in flags) {
                view.flagged = flags.flagged;
                const item = state.items.find(x => x.id === view.id);
                if (item) item.flagged = flags.flagged;
                renderReader(view);
                renderList(state.items.length);
            }
            if (flags.seen === false) {
                const item = state.items.find(x => x.id === view.id);
                if (item) item.seen = false;
                list.querySelector(`[data-id="${view.id}"]`)?.classList.add("is-unread");
                adjustUnread(view.accountId, view.folder, 1);
                toast("Označeno kao nepročitano.");
            }
        } catch (error) {
            toast(error.message, "danger");
        }
    }

    async function move(view, target) {
        try {
            await http.post(`/api/mail/messages/${view.id}/move`, { target }, { timeoutMs: 45000 });
            state.items = state.items.filter(x => x.id !== view.id);
            list.querySelector(`[data-id="${view.id}"]`)?.remove();
            state.openId = null;
            app.classList.remove("is-reading");
            reader.replaceChildren(el("div", { class: "pm-mailbox-reader-empty" }, icon("mail-open"), el("p", { text: target === "trash" ? "Mail je premešten u Otpad." : "Mail je arhiviran." })));
            if (!view.seen) unreadChanged();
        } catch (error) {
            toast(error.message, "danger");
        }
    }

    // ── Compose ──
    const dialog = document.getElementById("mailCompose");
    const form = dialog.querySelector("[data-compose-form]");
    const editor = dialog.querySelector("[data-compose-body]");
    const fileInput = dialog.querySelector("[data-compose-files]");
    const fileList = dialog.querySelector("[data-compose-file-list]");
    let files = [];
    const MAX_BYTES = 25 * 1024 * 1024;

    function renderFiles() {
        const total = files.reduce((sum, f) => sum + f.size, 0);
        fileList.replaceChildren(...files.map((file, index) => el("li", {},
            el("span", { text: `${file.name} · ${size(file.size)}` }),
            el("button", { type: "button", class: "pm-icon-action", "aria-label": `Ukloni ${file.name}`, onclick: () => { files.splice(index, 1); renderFiles(); } }, icon("x")))));
        fileList.classList.toggle("is-over", total > MAX_BYTES);
        if (total > MAX_BYTES) toast("Prilozi zajedno mogu imati najviše 25 MB.", "warning");
    }

    function accountOption() {
        return form.accountId.selectedOptions[0];
    }

    function syncAccountHints() {
        const option = accountOption();
        form.useTemplate.checked = option?.dataset.template === "true";
        dialog.querySelector("[data-compose-signature]").hidden = option?.dataset.signature !== "true";
    }

    function quoteBlock(view, header) {
        const box = el("div", {}, el("br"), el("br"),
            el("div", { text: header }),
            el("blockquote", { style: "margin:0 0 0 8px;padding-left:10px;border-left:3px solid #cdd8da;white-space:pre-wrap" }, view.quoteText || ""));
        return box.innerHTML;
    }

    function compose(mode, view) {
        form.reset();
        files = [];
        renderFiles();
        editor.innerHTML = "";
        form.inReplyToId.value = "";
        dialog.querySelectorAll("[data-compose-copy]").forEach(row => { row.hidden = true; });
        let title = "Novi mail";

        if (view) {
            if (state.accounts.some(a => a.id === view.accountId)) form.accountId.value = view.accountId;
            const own = (state.accounts.find(a => a.id === view.accountId)?.address || "").toLowerCase();
            const subject = view.subject || "";
            if (mode === "forward") {
                title = "Prosledi";
                form.subject.value = /^fwd?:/i.test(subject) ? subject : `Fwd: ${subject}`;
                editor.innerHTML = quoteBlock(view, `---------- Prosleđena poruka ----------\nOd: ${view.fromName} <${view.fromAddress}>\nDatum: ${longDate(view.date)}\nNaslov: ${subject}\nZa: ${view.to}`);
            } else {
                title = mode === "replyAll" ? "Odgovori svima" : "Odgovori";
                form.inReplyToId.value = view.id;
                form.subject.value = /^re:/i.test(subject) ? subject : `Re: ${subject}`;
                form.to.value = view.fromAddress;
                if (mode === "replyAll") {
                    const others = `${view.to}, ${view.cc || ""}`.split(",").map(x => x.trim()).filter(x => x && !x.toLowerCase().includes(own));
                    if (others.length) {
                        form.cc.value = others.join(", ");
                        dialog.querySelectorAll("[data-compose-copy]").forEach(row => { row.hidden = false; });
                    }
                }
                editor.innerHTML = quoteBlock(view, `${longDate(view.date)}, ${view.fromName || view.fromAddress} je napisao/la:`);
            }
        } else if (state.account) {
            form.accountId.value = state.account;
        }

        dialog.querySelector("[data-compose-title]").textContent = title;
        syncAccountHints();
        dialog.showModal();
        (form.to.value ? editor : form.to).focus();
        loadContacts();
    }

    let contactsLoaded = false;
    async function loadContacts() {
        if (contactsLoaded) return;
        contactsLoaded = true;
        try {
            const contacts = await http.get("/api/mail/contacts");
            document.getElementById("mailContacts").replaceChildren(...contacts.map(c =>
                el("option", { value: c.name ? `${c.name} <${c.address}>` : c.address })));
        } catch {
            contactsLoaded = false;
        }
    }

    async function closeCompose() {
        const dirty = editor.textContent.trim().length > 0 && !editor.textContent.includes("je napisao/la:") || files.length > 0;
        if (dirty && !await root.confirm("Odbaciti započeti mail?", { okText: "Odbaci", danger: true })) return;
        dialog.close();
    }

    async function send(event) {
        event.preventDefault();
        if (files.reduce((sum, f) => sum + f.size, 0) > MAX_BYTES) {
            toast("Prilozi zajedno mogu imati najviše 25 MB.", "danger");
            return;
        }

        const data = new FormData();
        data.set("accountId", form.accountId.value);
        data.set("to", form.to.value);
        data.set("cc", form.cc.value);
        data.set("bcc", form.bcc.value);
        data.set("subject", form.subject.value);
        data.set("html", editor.innerHTML);
        data.set("useTemplate", form.useTemplate.checked ? "true" : "false");
        if (form.inReplyToId.value) data.set("inReplyToId", form.inReplyToId.value);
        files.forEach(file => data.append("attachments", file, file.name));

        const button = dialog.querySelector("[data-compose-send]");
        button.disabled = true;
        try {
            const result = await http.post("/api/mail/send", data, { timeoutMs: 120000 });
            toast(result?.message || "Mail je poslat.", "success");
            dialog.close();
            if (state.folder === "sent") setTimeout(() => loadList(), 4000);
        } catch (error) {
            toast(error.message, "danger");
        } finally {
            button.disabled = false;
        }
    }

    dialog.querySelectorAll("[data-compose-close]").forEach(b => b.addEventListener("click", closeCompose));
    dialog.addEventListener("cancel", event => { event.preventDefault(); closeCompose(); });
    dialog.querySelector("[data-compose-cc]").addEventListener("click", () =>
        dialog.querySelectorAll("[data-compose-copy]").forEach(row => { row.hidden = !row.hidden; }));
    form.accountId.addEventListener("change", syncAccountHints);
    form.addEventListener("submit", send);
    fileInput.addEventListener("change", () => {
        files = files.concat(Array.from(fileInput.files || []));
        fileInput.value = "";
        renderFiles();
    });
    dialog.querySelectorAll("[data-cmd]").forEach(button => button.addEventListener("click", async () => {
        editor.focus();
        const command = button.dataset.cmd;
        if (command === "createLink") {
            // The question dialog takes the focus: keep the selected text to link it afterwards.
            const selection = window.getSelection();
            const range = selection.rangeCount ? selection.getRangeAt(0).cloneRange() : null;
            const url = await root.prompt("Adresa linka", { placeholder: "https://…" });
            editor.focus();
            if (range) { selection.removeAllRanges(); selection.addRange(range); }
            if (url && /^(https?:|mailto:)/i.test(url)) document.execCommand("createLink", false, url);
            else if (url) toast("Link mora da počinje sa https://, http:// ili mailto:", "warning");
            return;
        }
        document.execCommand(command, false);
    }));

    // ── Toolbar of the list ──
    let searchTimer = 0;
    search.addEventListener("input", () => {
        clearTimeout(searchTimer);
        searchTimer = setTimeout(() => { state.q = search.value.trim(); state.page = 1; loadList(); }, 300);
    });
    unreadToggle.addEventListener("click", () => {
        state.unread = !state.unread;
        unreadToggle.setAttribute("aria-pressed", String(state.unread));
        unreadToggle.classList.toggle("is-on", state.unread);
        state.page = 1;
        loadList();
    });
    app.querySelector("[data-mail-refresh]").addEventListener("click", async () => {
        await Promise.all(state.accounts.map(a => http.post(`/api/mail/accounts/${a.id}/sync`).catch(() => null)));
        toast("Proveravam nove mailove…");
        setTimeout(async () => { await loadAccounts(); await loadList(); }, 5000);
    });
    more.addEventListener("click", () => { state.page += 1; loadList(true); });
    app.querySelector("[data-mail-compose]").addEventListener("click", () => compose("new"));

    // New mail while the page is open (mail.js hears "mailUnread" from the server).
    document.addEventListener("promap:mail-unread-changed", async () => {
        await loadAccounts();
        if (state.page === 1 && !state.openId) await loadList();
    });

    loadAccounts().then(() => loadList());
})();
