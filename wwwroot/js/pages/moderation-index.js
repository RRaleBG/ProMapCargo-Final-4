(function ($) {
    "use strict";

    // Moderacija. The server renders counters, the queue (change requests and drivers' costs)
    // and the chosen item's panel (Pages/Moderation/Index.cshtml, _ModerationPanel.cshtml); a
    // decision is a normal form POST. Search and filters: js/core/live-search.js. This script
    // only loads the panel of another item (?handler=Panel&kind=) and keeps the choice in the address.

    const $root = $('[data-module="moderation"]');
    if (!$root.length) return;

    let request = null;

    function choose(id, kind) {
        if (!id) return;
        kind = kind === "cost" ? "cost" : "request";
        $root.find(".moderation-request[data-id]").each(function () {
            $(this).toggleClass("selected", $(this).attr("data-id") === id && $(this).attr("data-kind") === kind);
        });
        const address = `/moderation?${kind}=${encodeURIComponent(id)}`;
        history.replaceState(null, "", address);
        $("#refreshModeration").attr("href", address);

        request?.abort();
        const $panel = $("#moderationDetail").attr("aria-busy", "true");
        request = $.get("/moderation", { handler: "Panel", id, kind })
            .done(html => $panel.html(html))
            .fail((xhr, status) => {
                if (status !== "abort") {
                    window.ProMapCargo?.toast?.show?.({ title: "Moderacija", text: "Detalji zahteva nisu učitani." }, "warning");
                }
            })
            .always(() => $panel.removeAttr("aria-busy"));
    }

    $root.on("click", ".moderation-request[data-id]", function () { choose($(this).attr("data-id"), $(this).attr("data-kind")); });
    $root.on("keydown", ".moderation-request[data-id]", function (event) {
        if (event.key === "Enter" || event.key === " ") {
            event.preventDefault();
            choose($(this).attr("data-id"), $(this).attr("data-kind"));
        }
    });
})(window.jQuery);
