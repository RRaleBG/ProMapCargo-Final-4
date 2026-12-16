(function () {
    "use strict";
    // RMPD notification: a crossing chosen from the list fills its road, voivodeship and position,
    // and only the places that fit the loading/unloading country are shown.
    const data = document.getElementById("rmpdCrossingData");
    const load = document.getElementById("Input_CountryLoad");
    const unload = document.getElementById("Input_CountryUnload");
    if (!data || !load || !unload) return;

    const crossings = JSON.parse(data.textContent);

    document.querySelectorAll("[data-rmpd-crossing]").forEach(input => input.addEventListener("change", () => {
        const crossing = crossings.find(c => c.name === input.value.trim());
        if (!crossing) return;
        const id = input.id.replace(/Place$/, "");
        document.getElementById(id + "Road").value = crossing.road;
        document.getElementById(id + "Province").value = crossing.province;
        document.getElementById(id + "Lat").value = crossing.latitude;
        document.getElementById(id + "Lon").value = crossing.longitude;
    }));

    const show = (key, visible) => { document.querySelector(`[data-rmpd-place="${key}"]`).hidden = !visible; };
    const isPoland = input => input.value.trim().toUpperCase() === "PL";
    function update() {
        show("Entry", !isPoland(load));
        show("StartInPoland", isPoland(load));
        show("Exit", !isPoland(unload));
        show("EndInPoland", isPoland(unload));
    }

    load.addEventListener("input", update);
    unload.addEventListener("input", update);
    update();
})();
