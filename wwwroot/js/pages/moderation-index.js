(function ($) {
    "use strict";

    // Moderacija. The server renders counters, the queue and the chosen request's panel
    // (Pages/Moderation/Index.cshtml, _ModerationPanel.cshtml); a decision is a normal form
    // POST. Search and filters: js/core/live-search.js. This script only loads the panel of
    // another request (?handler=Panel) and keeps the choice in the address.

    const $root = $('[data-module="moderation"]');
    if (!$root.length) return;

    let request = null;

    function choose(id) {
        if (!id) return;
        $root.find(".moderation-request[data-id]").each(function () {
            $(this).toggleClass("selected", $(this).attr("data-id") === id);
        });
        history.replaceState(null, "", `/moderation?request=${encodeURIComponent(id)}`);
        $("#refreshModeration").attr("href", `/moderation?request=${encodeURIComponent(id)}`);

        request?.abort();
        const $panel = $("#moderationDetail").attr("aria-busy", "true");
        request = $.get("/moderation", { handler: "Panel", id })
            .done(html => $panel.html(html))
            .fail((xhr, status) => {
                if (status !== "abort") {
                    window.ProMapCargo?.toast?.show?.({ title: "Moderacija", text: "Detalji zahteva nisu učitani." }, "warning");
                }
            })
            .always(() => $panel.removeAttr("aria-busy"));
    }

    $root.on("click", ".moderation-request[data-id]", function () { choose($(this).attr("data-id")); });
    $root.on("keydown", ".moderation-request[data-id]", function (event) {
        if (event.key === "Enter" || event.key === " ") {
            event.preventDefault();
            choose($(this).attr("data-id"));
        }
    });
})(window.jQuery);
