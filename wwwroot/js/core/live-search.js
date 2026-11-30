/*
 * Live search and filters for every list page (jQuery).
 *
 * The page renders the list on the server (its PageModel); this only shows and hides what
 * matches while the user types or picks a filter, or, for lists too large to send whole,
 * asks the page's own handler for the matching rows and puts the returned HTML in place.
 *
 * Client mode (rows already on the page):
 *   <section data-live-list data-live-rows="tr[data-row]" data-live-count="#count"
 *            data-live-count-text="{shown} od {total}">
 *     <input type="search" data-live-search>            text: every word must appear
 *     <select data-live-field="status">                 row's data-status must equal the value
 *     <button data-live-chip="status" data-value="x">   chip that sets a field filter
 *     ... rows with data-search="text to match" (falls back to the row text) ...
 *   </section>
 *
 * Server mode (big lists: audit, errors, alerts):
 *   <form data-live-server data-live-handler="Results" data-live-target="#results"> ... </form>
 *   Every change (300 ms after typing stops) sends GET ?handler=Results&<form fields> and puts
 *   the answer (a Razor partial) into the target. Older answers never overwrite newer ones.
 *
 * Matching ignores case, diacritics and the Cyrillic/Latin script ("cacak" finds "Чачак").
 * Events: "live:filtered" on the list after each filtering, with { shown, total }.
 */
(function ($) {
    "use strict";

    if (!$) {
        return;
    }

    const cyrillic = {
        а: "a", б: "b", в: "v", г: "g", д: "d", ђ: "dj", е: "e", ж: "z", з: "z", и: "i", ј: "j", к: "k",
        л: "l", љ: "lj", м: "m", н: "n", њ: "nj", о: "o", п: "p", р: "r", с: "s", т: "t", ћ: "c", у: "u",
        ф: "f", х: "h", ц: "c", ч: "c", џ: "dz", ш: "s",
    };

    // Same idea as TextNormalizer.Key on the server: one search key for Latin, Cyrillic,
    // with or without diacritics.
    function key(text) {
        return String(text ?? "")
            .toLowerCase()
            .replace(/[а-џ]/g, c => cyrillic[c] ?? c)
            .replace(/đ/g, "dj")
            .normalize("NFD")
            .replace(/[̀-ͯ]/g, "")
            .replace(/\s+/g, " ")
            .trim();
    }

    function debounce(fn, ms) {
        let timer = 0;
        return function (...args) {
            clearTimeout(timer);
            timer = setTimeout(() => fn.apply(this, args), ms);
        };
    }

    // ---- Client mode ----

    function initList($list) {
        if ($list.data("liveReady")) {
            return;
        }
        $list.data("liveReady", true);

        const rowSelector = $list.data("liveRows") || "[data-search]";
        const $count = $($list.data("liveCount") || []);
        const countText = $list.data("liveCountText") || "{shown} od {total}";
        // Attribute holding a row's search text (data-search by default).
        const searchAttr = $list.data("liveSearchAttr") || "data-search";
        // Extra class of an active chip, for pages styled before this module.
        const activeClass = $list.data("liveActiveClass") || "";
        const fields = {};

        // Search keys are computed once per row (and again when rows are replaced).
        function rows() {
            return $list.find(rowSelector).each(function () {
                const $row = $(this);
                if ($row.data("liveKey") === undefined) {
                    $row.data("liveKey", key($row.attr(searchAttr) ?? $row.text()));
                }
            });
        }

        // Optional paging: data-live-page-size, a pager (buttons) and an info line.
        const pageSize = Number($list.data("livePageSize")) || 0;
        const $pager = $($list.data("livePager") || []);
        const $pageInfo = $($list.data("livePageInfo") || []);
        const pageInfoText = $list.data("livePageInfoText") || "Prikaz {from}–{to} od {shown}";
        let page = 1;

        // Chips show the field filters they stand for (also after the page replaced them).
        function markChips() {
            $list.find("[data-live-chip]").each(function () {
                const name = $(this).data("liveChip");
                const active = String($(this).data("value") ?? "") === (fields[name] ?? "");
                $(this).toggleClass("is-active", active).toggleClass(activeClass, active).attr("aria-pressed", String(active));
            });
        }

        function matches($row, words) {
            const text = $row.data("liveKey");
            if (!words.every(word => text.includes(word))) return false;
            for (const [name, value] of Object.entries(fields)) {
                // Whole value ("Auto Prevoz d.o.o."), or one of several space-separated ones (dates).
                const own = String($row.attr(`data-${name}`) ?? "");
                if (value && own !== value && !own.split(" ").includes(value)) return false;
            }
            return true;
        }

        function apply(keepPage) {
            if (keepPage !== true) page = 1;
            const words = key($list.find("[data-live-search]").val()).split(" ").filter(Boolean);
            const $rows = rows();
            const found = $rows.filter(function () { return matches($(this), words); });
            const shown = found.length;
            const pages = pageSize ? Math.max(1, Math.ceil(shown / pageSize)) : 1;
            page = Math.min(Math.max(1, page), pages);
            const from = pageSize ? (page - 1) * pageSize : 0;
            const visible = pageSize ? found.slice(from, from + pageSize) : found;

            $rows.prop("hidden", true);
            visible.prop("hidden", false);

            $count.text(countText.replace("{shown}", shown).replace("{total}", $rows.length));
            $list.toggleClass("live-empty", shown === 0);
            // "Nothing matches" only when there is something to match (an empty list has its own text).
            if ($rows.length) $list.find("[data-live-empty]").toggle(shown === 0);

            if (pageSize) {
                $pageInfo.text(pageInfoText
                    .replace("{from}", shown === 0 ? 0 : from + 1)
                    .replace("{to}", from + visible.length)
                    .replace("{shown}", shown));
                const button = (target, label, off, active) =>
                    $("<button type=\"button\" class=\"pm-pagination-btn\">")
                        .toggleClass("active", !!active)
                        .attr("data-live-page", target)
                        .prop("disabled", !!off)
                        .text(label);
                $pager.empty().append(button(page - 1, "‹", page === 1));
                for (let number = 1; number <= pages; number++) $pager.append(button(number, number, false, number === page));
                $pager.append(button(page + 1, "›", page === pages));
            }

            $list.trigger("live:filtered", { shown, total: $rows.length });
        }

        $pager.on("click", "[data-live-page]", function () {
            if (this.disabled) return;
            page = Number($(this).attr("data-live-page"));
            apply(true);
        });

        // "Poništi": every search and filter back to empty.
        $list.on("click", "[data-live-reset]", function (event) {
            event.preventDefault();
            $list.find("[data-live-search]").val("");
            $list.find("[data-live-field]").val("");
            Object.keys(fields).forEach(name => { fields[name] = ""; });
            markChips();
            apply();
        });

        $list.on("input", "[data-live-search]", () => apply());
        $list.on("change", "[data-live-field]", function () {
            fields[$(this).data("liveField")] = $(this).val();
            apply();
        });
        $list.on("click", "[data-live-chip]", function (event) {
            event.preventDefault();
            const $chip = $(this);
            const name = $chip.data("liveChip");
            const value = String($chip.data("value") ?? "");
            // A second tap on an active chip clears it (an "all" chip has an empty value).
            fields[name] = fields[name] === value && value !== "" ? "" : value;
            markChips();
            $list.find(`[data-live-field="${name}"]`).val(fields[name]);
            apply();
        });
        // Rows replaced by the page (refresh): new keys, same filters.
        // The page replaced rows or chips (periodic refresh): same filters, new rows.
        $list.on("live:refresh", () => { markChips(); apply(true); });

        $list.find("[data-live-field]").each(function () {
            fields[$(this).data("liveField")] = $(this).val();
        });
        apply();
    }

    // ---- Server mode ----

    function initServer($form) {
        if ($form.data("liveReady")) {
            return;
        }
        $form.data("liveReady", true);

        const $target = $($form.data("liveTarget"));
        const handler = $form.data("liveHandler") || "Results";
        let request = null;
        let sequence = 0;

        function load() {
            const ticket = ++sequence;
            request?.abort();
            $target.attr("aria-busy", "true");
            const query = $form.serialize();
            request = $.ajax({
                url: `${window.location.pathname}?handler=${encodeURIComponent(handler)}&${query}`,
                method: "GET",
                dataType: "html",
                headers: { "X-Requested-With": "XMLHttpRequest" },
            })
                .done(html => {
                    if (ticket !== sequence) return;
                    $target.html(html);
                    window.lucide?.createIcons?.();
                    // The address keeps the filters, so a reload or a shared link shows the same list.
                    history.replaceState(null, "", `${window.location.pathname}?${query}`);
                    $form.trigger("live:loaded");
                })
                .fail((xhr, status) => {
                    if (status === "abort" || ticket !== sequence) return;
                    window.ProMapCargo?.toast?.show?.({ title: "Pretraga", text: "Rezultati nisu učitani. Pokušajte ponovo." }, "warning");
                })
                .always(() => {
                    if (ticket === sequence) $target.removeAttr("aria-busy");
                });
        }

        $form.on("input", "input[type=search], input[type=text]", debounce(load, 300));
        $form.on("change", "select, input[type=checkbox], input[type=radio], input[type=date]", load);
        $form.on("submit", event => {
            event.preventDefault();
            load();
        });
    }

    function init(root) {
        $(root).find("[data-live-list]").addBack("[data-live-list]").each(function () { initList($(this)); });
        $(root).find("[data-live-server]").addBack("[data-live-server]").each(function () { initServer($(this)); });
    }

    window.ProMapCargo = window.ProMapCargo || {};
    window.ProMapCargo.liveSearch = { init, key };

    $(() => init(document));
})(window.jQuery);
