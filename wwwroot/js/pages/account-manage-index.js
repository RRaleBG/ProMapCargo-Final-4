// Profile: the chosen photo is shown and saved right away (no separate save button).
(() => {
    "use strict";

    const upload = document.getElementById("avatarUpload");
    const form = document.getElementById("avatarForm");
    if (!upload || !form) {
        return;
    }

    // The photo is shown at most a few hundred pixels wide, so it is made small in the
    // browser before it is sent: any picture the browser can open (PNG, JPG, WEBP, GIF, AVIF,
    // BMP, any size) becomes a JPEG of at most this many pixels on its longer side. A 12 MB
    // PNG from a phone used to be refused for its size.
    const MAX_SIDE = 640;
    const MAX_INPUT_BYTES = 40 * 1024 * 1024;
    const MAX_UPLOAD_BYTES = 5 * 1024 * 1024;

    const toast = (message, type) => window.ProMapCargo?.toast?.show(message, type || "danger");

    async function shrink(file) {
        let bitmap;
        try {
            bitmap = await createImageBitmap(file);
        } catch {
            return null; // not a picture the browser can open
        }

        const scale = Math.min(1, MAX_SIDE / Math.max(bitmap.width, bitmap.height));
        const canvas = document.createElement("canvas");
        canvas.width = Math.max(1, Math.round(bitmap.width * scale));
        canvas.height = Math.max(1, Math.round(bitmap.height * scale));
        const context = canvas.getContext("2d");
        // JPEG has no transparency: a transparent PNG gets a dark background, not a black one by accident.
        context.fillStyle = "#0b1b17";
        context.fillRect(0, 0, canvas.width, canvas.height);
        context.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
        bitmap.close?.();

        const blob = await new Promise(resolve => canvas.toBlob(resolve, "image/jpeg", 0.9));
        return blob ? new File([blob], "profil.jpg", { type: "image/jpeg" }) : null;
    }

    upload.addEventListener("change", async () => {
        const file = upload.files?.[0];
        if (!file) {
            return;
        }

        if (file.size > MAX_INPUT_BYTES) {
            toast("Slika je prevelika (najviše 40 MB).");
            upload.value = "";
            return;
        }

        const small = await shrink(file);
        if (!small && file.size > MAX_UPLOAD_BYTES) {
            toast("Pregledač ne može da otvori ovu sliku, a prevelika je da se pošalje kakva jeste. Sačuvajte je kao JPG ili PNG.");
            upload.value = "";
            return;
        }

        // The prepared picture replaces the chosen file in the form; a picture the browser
        // could not open goes as it is and the server decides.
        if (small) {
            try {
                const transfer = new DataTransfer();
                transfer.items.add(small);
                upload.files = transfer.files;
            } catch {
                // Very old browsers cannot replace the file: the original is sent.
            }
        }

        const shown = upload.files?.[0] || file;
        const image = document.getElementById("avatarImage");
        const initials = document.getElementById("avatarInitials");
        if (image) {
            image.src = URL.createObjectURL(shown);
            image.hidden = false;
        }
        if (initials) {
            initials.hidden = true;
        }

        form.requestSubmit();
    });
})();

// Mail nalozi: one dialog adds or edits an account. A preset fills the server data on the
// server side, so only "Ostalo" shows the IMAP/SMTP fields; a ProMap mailbox edits only its
// name, signature and template (the app holds its password).
(() => {
    "use strict";

    const dialog = document.getElementById("mailAccountDialog");
    if (!dialog) {
        return;
    }

    const field = name => dialog.querySelector(`[data-field="${name}"]`);
    const provider = field("provider");
    const hint = dialog.querySelector("[data-provider-hint]");
    const manual = dialog.querySelector("[data-manual]");
    const title = dialog.querySelector("[data-mail-title]");
    const passwordNote = dialog.querySelector("[data-password-note]");

    function showProvider() {
        const option = provider.selectedOptions[0];
        const text = option?.dataset.hint || "";
        hint.textContent = text;
        hint.hidden = !text || provider.closest("[data-server-only]").hidden;
        manual.hidden = provider.value !== "other" || provider.closest("[data-server-only]").hidden;
    }

    function open(data) {
        const editing = Boolean(data.id);
        const proMapBox = data.promapBox === "true";
        title.textContent = editing ? "Izmena mail naloga" : "Poveži mail nalog";
        field("id").value = data.id || "";
        provider.value = data.provider || "gmail";
        field("displayName").value = data.displayName || "";
        field("address").value = data.address || "";
        field("password").value = "";
        field("password").required = !editing && !proMapBox;
        field("address").required = !proMapBox;
        field("userName").value = data.userName && data.userName !== data.address ? data.userName : "";
        field("imapHost").value = data.imapHost || "";
        field("imapPort").value = data.imapPort || "993";
        field("imapSecurity").value = data.imapSecurity || "SslOnConnect";
        field("smtpHost").value = data.smtpHost || "";
        field("smtpPort").value = data.smtpPort || "587";
        field("smtpSecurity").value = data.smtpSecurity || "StartTls";
        field("signature").value = data.signature || "";
        field("useTemplate").checked = data.useTemplate === "true";
        passwordNote.hidden = !editing;
        dialog.querySelectorAll("[data-server-only]").forEach(el => { el.hidden = proMapBox; });
        showProvider();
        dialog.showModal();
        (proMapBox ? field("displayName") : field("address")).focus();
    }

    provider.addEventListener("change", showProvider);
    document.querySelector("[data-mail-account-new]")?.addEventListener("click", () => open({}));
    document.querySelectorAll("[data-mail-account-edit]").forEach(button =>
        button.addEventListener("click", () => open(button.dataset)));
    dialog.querySelectorAll("[data-mail-close]").forEach(button => button.addEventListener("click", () => dialog.close()));
    dialog.addEventListener("click", event => { if (event.target === dialog) dialog.close(); });
    dialog.querySelector("form").addEventListener("submit", event => {
        const button = event.target.querySelector("[type=submit]");
        button.disabled = true;
        button.textContent = "Proveravam vezu…";
    });
})();
