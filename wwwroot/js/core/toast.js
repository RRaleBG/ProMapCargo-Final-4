(() => {
    "use strict";
    const root = window.ProMapCargo = window.ProMapCargo || {};

    // How long a toast stays (ms) when the caller does not say: errors need time to be read.
    const DefaultTimeout = { success: 4000, info: 4500, warning: 6500, danger: 8000 };
    const MaxVisible = 4;
    const LeaveMs = 180;

    function ensureHost() {
        let host = document.getElementById("pm-toast-host");
        if (host) {
            return host;
        }

        host = document.createElement("div");
        host.id = "pm-toast-host";
        host.setAttribute("aria-live", "polite");
        host.setAttribute("aria-atomic", "false");
        document.body.appendChild(host);
        return host;
    }

    function iconFor(type) {
        return {
            success: "check",
            warning: "triangle-alert",
            danger: "circle-alert",
            info: "info",
        }[type] || "info";
    }

    function textOf(message) {
        return message && typeof message === "object"
            ? `${message.title ?? ""}\n${message.text ?? ""}`
            : String(message ?? "");
    }

    // A timer that stops while the pointer or keyboard focus is on the toast.
    function pausableTimer(item, timeout, onDone) {
        let left = timeout;
        let started = Date.now();
        let handle = window.setTimeout(onDone, left);
        const pause = () => {
            if (!handle) return;
            window.clearTimeout(handle);
            handle = 0;
            left = Math.max(400, left - (Date.now() - started));
        };
        const resume = () => {
            if (handle) return;
            started = Date.now();
            handle = window.setTimeout(onDone, left);
        };
        item.addEventListener("mouseenter", pause);
        item.addEventListener("mouseleave", resume);
        item.addEventListener("focusin", pause);
        item.addEventListener("focusout", resume);
        return () => window.clearTimeout(handle);
    }

    // message: string, or { title, text } for a bold title line above the text.
    // timeout: ms; 0 keeps the toast until it is closed; omitted = by type.
    function show(message, type = "info", timeout) {
        const kind = DefaultTimeout[type] ? type : "info";
        const ms = typeof timeout === "number" ? timeout : DefaultTimeout[kind];
        const host = ensureHost();

        // The same message again (double click, repeated poll error): count it, do not stack it.
        const key = `${kind}|${textOf(message)}`;
        const twin = [...host.children].find(x => x.dataset.toastKey === key && !x.classList.contains("is-leaving"));
        if (twin?.pmToast) {
            twin.pmToast.repeat();
            return twin.pmToast.handle;
        }

        const item = document.createElement("article");
        item.className = `pm-toast pm-toast--${kind}`;
        item.dataset.toastKey = key;
        item.setAttribute("role", kind === "danger" ? "alert" : "status");

        const iconWrap = document.createElement("span");
        iconWrap.className = "pm-toast-icon-wrap";
        const icon = document.createElement("i");
        icon.className = "pm-toast-icon";
        icon.dataset.lucide = iconFor(kind);
        icon.setAttribute("aria-hidden", "true");
        iconWrap.appendChild(icon);

        const content = document.createElement("p");
        content.className = "pm-toast-message";
        let countHolder = content;
        if (message && typeof message === "object") {
            if (message.title) {
                const title = document.createElement("strong");
                title.className = "pm-toast-title";
                title.textContent = String(message.title);
                content.appendChild(title);
                countHolder = title;
            }
            content.appendChild(document.createTextNode(String(message.text ?? "")));
        } else {
            content.textContent = String(message ?? "");
        }

        const close = document.createElement("button");
        close.type = "button";
        close.className = "pm-toast-close";
        close.setAttribute("aria-label", "Zatvori obaveštenje");
        close.dataset.toastClose = "true";
        const closeIcon = document.createElement("i");
        closeIcon.dataset.lucide = "x";
        closeIcon.setAttribute("aria-hidden", "true");
        close.appendChild(closeIcon);

        item.append(iconWrap, content, close);

        let progress = null;
        if (ms > 0) {
            progress = document.createElement("span");
            progress.className = "pm-toast-progress";
            progress.style.animationDuration = `${ms}ms`;
            item.appendChild(progress);
        }

        host.appendChild(item);
        if (root.icons?.refresh) {
            root.icons.refresh(item);
        } else {
            window.lucide?.createIcons?.();
        }

        let stopTimer = () => {};
        let removed = false;
        const remove = () => {
            if (removed) return;
            removed = true;
            stopTimer();
            item.classList.add("is-leaving");
            window.setTimeout(() => item.remove(), LeaveMs);
        };
        const startTimer = () => {
            stopTimer();
            if (ms > 0) stopTimer = pausableTimer(item, ms, remove);
        };
        close.addEventListener("click", remove);
        startTimer();

        let count = 1;
        const handle = { close: remove, element: item };
        item.pmToast = {
            handle,
            repeat() {
                count += 1;
                let badge = countHolder.querySelector(".pm-toast-count");
                if (!badge) {
                    badge = document.createElement("span");
                    badge.className = "pm-toast-count";
                    countHolder.appendChild(badge);
                }
                badge.textContent = `×${count}`;
                if (progress) {
                    // Restart the bar and the time for the repeated message.
                    progress.style.animation = "none";
                    void progress.offsetWidth;
                    progress.style.animation = "";
                    progress.style.animationDuration = `${ms}ms`;
                }
                startTimer();
            },
        };

        // Oldest first out when too many are open.
        const open = [...host.children].filter(x => !x.classList.contains("is-leaving"));
        open.slice(0, Math.max(0, open.length - MaxVisible)).forEach(x => x.pmToast?.handle.close());

        return handle;
    }

    // Esc closes the newest toast.
    document.addEventListener("keydown", event => {
        if (event.key !== "Escape") return;
        // An open dialog owns Esc.
        if (document.querySelector("dialog[open], .open[role=dialog], .pm-modal.open, [aria-modal=true]:not([hidden])")) return;
        const host = document.getElementById("pm-toast-host");
        const open = host ? [...host.children].filter(x => !x.classList.contains("is-leaving")) : [];
        open.at(-1)?.pmToast?.handle.close();
    });

    root.toast = {
        show,
        success(message, timeout) { return show(message, "success", timeout); },
        warning(message, timeout) { return show(message, "warning", timeout); },
        error(message, timeout) { return show(message, "danger", timeout); },
        info(message, timeout) { return show(message, "info", timeout); },
    };

    // Server messages (TempData "Toast.*") rendered by Pages/Shared/_Toasts.cshtml.
    window.addEventListener("load", () => {
        document.querySelectorAll("[data-server-toast]").forEach(element => {
            show(element.textContent || "", element.dataset.serverToast || "info");
            element.remove();
        });
    });
})();
