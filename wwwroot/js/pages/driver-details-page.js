(() => {
    "use strict";

    // The page is rendered by the server; this script only adds and deletes manual EES stays.
    const root = document.getElementById("driverDetailsPage");
    const http = window.ProMapCargo?.http;
    const driverId = root?.dataset.driverId;
    if (!driverId || !http) return;

    const toast = window.ProMapCargo?.toast;

    document.getElementById("eesStayForm")?.addEventListener("submit", async function (event) {
        event.preventDefault();
        const form = new FormData(event.currentTarget);
        try {
            await http.post(`/api/ees/drivers/${encodeURIComponent(driverId)}/stays`, {
                enteredOn: form.get("enteredOn"),
                exitedOn: form.get("exitedOn") || null,
                note: form.get("note") || null,
            });
            window.location.reload();
        } catch (error) {
            toast?.error(error?.message || "Boravak nije sačuvan.");
        }
    });

    document.getElementById("eesStays")?.addEventListener("click", async function (event) {
        const id = event.target?.closest?.("[data-ees-delete]")?.dataset.eesDelete;
        if (!id || !await window.ProMapCargo.confirm("Obrisati ovaj boravak?", { danger: true })) return;
        try {
            await http.delete(`/api/ees/stays/${encodeURIComponent(id)}`);
            window.location.reload();
        } catch (error) {
            toast?.error(error?.message || "Boravak nije obrisan.");
        }
    });
})();
