// Profile: the chosen photo is shown and saved right away (no separate save button).
(() => {
    "use strict";

    const upload = document.getElementById("avatarUpload");
    const form = document.getElementById("avatarForm");
    if (!upload || !form) {
        return;
    }

    upload.addEventListener("change", () => {
        const file = upload.files?.[0];
        if (!file) {
            return;
        }

        if (!["image/jpeg", "image/png", "image/webp"].includes(file.type) || file.size > 5 * 1024 * 1024) {
            window.ProMapCargo?.toast?.show("Slika mora biti JPG, PNG ili WEBP i manja od 5 MB.", "danger");
            upload.value = "";
            return;
        }

        const image = document.getElementById("avatarImage");
        const initials = document.getElementById("avatarInitials");
        if (image) {
            image.src = URL.createObjectURL(file);
            image.hidden = false;
        }
        if (initials) {
            initials.hidden = true;
        }

        form.requestSubmit();
    });
})();
