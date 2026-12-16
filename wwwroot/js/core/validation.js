// The one validation of every field in the web app. Nothing has to be added to a page:
// - rules come from the field itself (required, type, min, max, minlength, pattern) and from the
//   data-val-* attributes ASP.NET renders for asp-for (the same rules and messages as the server's);
// - a wrong field gets the red border (aria-invalid) and a message under it, the form is not sent,
//   the first wrong field is focused and a toast says how many there are;
// - errors found by the server (ModelState, rendered by _Toasts.cshtml) land on their fields too;
// - a format the user could not guess (SENT number, range...) is shown under the field as a hint.
// A form with its own steps or tabs says data-validate="own" and calls ProMapCargo.validation itself.
(() => {
    "use strict";
    const root = window.ProMapCargo = window.ProMapCargo || {};

    const Fields = "input:not([type=hidden]):not([type=submit]):not([type=button]):not([type=reset]):not([type=image]), select, textarea";
    // Boxes drawn around a field (icon, unit, currency): the message goes below the whole box.
    const Wrappers = ".pm-input-wrap, .vehicle-input-unit, .finance-money-input, .pm-search-wrap";
    // ValidationMessages.Implicit on the server: the property just is not nullable. The server has the
    // last word there (some pages fill it in themselves), so the browser does not stop the form.
    const ImplicitRequired = "Nedostaje vrednost.";
    let nextId = 0;

    const isText = field => field.tagName === "TEXTAREA" || field.tagName === "INPUT" && !["checkbox", "radio", "file"].includes(field.type);
    const serbian = (message, fallback) => message && !/^The (field |value |[A-Z]\w* field )/.test(message) ? message : fallback;
    const characters = n => n % 10 === 1 && n % 100 !== 11 ? `${n} znak` : `${n} znakova`;
    const shown = field => field.getClientRects().length > 0 && !field.closest("[hidden]");
    const decimal = value => String(value).replace(".", ",");

    function day(value) {
        const [y, m, d] = String(value).slice(0, 10).split("-");
        return d ? `${d}.${m}.${y}.` : value;
    }

    function matches(pattern, value) {
        try {
            return new RegExp(`^(?:${pattern})$`).test(value);
        } catch {
            return true; // A .NET-only expression: the server checks it.
        }
    }

    function lengths(field) {
        const data = field.dataset;
        return {
            min: Number(field.getAttribute("minlength") || data.valLengthMin || data.valMinlengthMin || 0),
            max: Number(data.valLengthMax || data.valMaxlengthMax || field.getAttribute("maxlength") || 0),
        };
    }

    function lengthText({ min, max }) {
        if (min && min === max) return `Tačno ${characters(min)}.`;
        if (min && max && max <= 40) return `Od ${min} do ${characters(max)}.`;
        return min ? `Najmanje ${characters(min)}.` : `Najviše ${characters(max)}.`;
    }

    function rangeText(min, max, show) {
        if (min !== "" && max !== "") return `Dozvoljeno je od ${show(min)} do ${show(max)}.`;
        return min !== "" ? `Najmanje ${show(min)}.` : `Najviše ${show(max)}.`;
    }

    // What is wrong with the field, in Serbian; "" when it is fine.
    function problem(field) {
        if (!field.willValidate) return "";
        const { validity, dataset: data } = field;
        const value = field.value;
        const empty = isText(field) || field.tagName === "SELECT" ? !value.trim() : field.type === "file" ? !field.files.length : false;

        if (validity.customError) return field.validationMessage;
        if (validity.badInput) return field.type === "number" ? "Unesite broj." : "Unesite ispravan datum.";
        if (validity.valueMissing && !isText(field) && field.tagName !== "SELECT") {
            return field.type === "file" ? "Izaberite fajl." : field.type === "radio" ? "Izaberite jednu mogućnost." : "Potvrdite ovo polje.";
        }
        if (empty) {
            const explicit = data.valRequired && data.valRequired !== ImplicitRequired && !["checkbox", "radio"].includes(field.type);
            if (!field.required && !explicit) return "";
            return serbian(explicit ? data.valRequired : "", field.tagName === "SELECT" ? "Izaberite vrednost." : "Obavezno polje.");
        }
        if (!isText(field)) return "";

        if (field.type === "email" && validity.typeMismatch || data.valEmail && !/^[^\s@]+@[^\s@]+$/.test(value.trim())) {
            return serbian(data.valEmail, "Unesite ispravnu e-adresu, npr. ime@firma.com.");
        }
        if (validity.typeMismatch) return "Unesite celu adresu, npr. https://primer.rs.";
        if (data.valRegexPattern && !matches(data.valRegexPattern, value)) return serbian(data.valRegex, "Vrednost nije u ispravnom obliku.");
        if (validity.patternMismatch) return field.title || "Vrednost nije u ispravnom obliku.";

        const size = lengths(field);
        if (field.type !== "number" && (size.min && value.length < size.min || size.max && value.length > size.max)) {
            return serbian(data.valLength || data.valMinlength || data.valMaxlength, lengthText(size));
        }

        const dates = ["date", "datetime-local", "month"].includes(field.type);
        if (validity.rangeUnderflow || validity.rangeOverflow) return rangeText(field.min, field.max, dates ? day : decimal);
        if (data.valRangeMin !== undefined || data.valRangeMax !== undefined) {
            const number = Number(value.trim().replace(",", "."));
            if (Number.isNaN(number) || number < Number(data.valRangeMin) || number > Number(data.valRangeMax)) {
                return serbian(data.valRange, rangeText(data.valRangeMin ?? "", data.valRangeMax ?? "", decimal));
            }
        }
        // Forms with novalidate never checked the step; a stored 12.345 must stay saveable there.
        if (validity.stepMismatch && !field.form?.noValidate) return `Unesite broj u koraku od ${decimal(field.step || 1)}.`;

        if (data.valEqualtoOther) {
            const name = data.valEqualtoOther.replace(/^\*\./, field.name.includes(".") ? field.name.replace(/[^.]+$/, "") : "");
            const other = field.form?.elements.namedItem(name);
            if (other && other.value !== value) return serbian(data.valEqualto, "Vrednosti se ne poklapaju.");
        }
        return "";
    }

    const anchorOf = field => field.closest(Wrappers) || (["checkbox", "radio"].includes(field.type) && field.closest("label")) || field;

    // The message line of the field: the page's own one when it has it, otherwise made once.
    function lineOf(field, create) {
        if (field.pmLine?.isConnected) return field.pmLine;
        const scope = field.form || document;
        let line = field.name ? scope.querySelector(`[data-valmsg-for="${CSS.escape(field.name)}"]`) : null;
        line = line || (field.id ? document.getElementById(`${field.id}-error`) : null);
        if (!line && create) {
            line = document.createElement("div");
            line.id = `${field.id || `pm-field-${++nextId}`}-error`;
            anchorOf(field).insertAdjacentElement("afterend", line);
        }
        if (line) {
            line.classList.add("pm-field-msg");
            if (!line.id) line.id = `pm-field-${++nextId}-error`;
            field.pmLine = line;
        }
        return line;
    }

    function describe(field, line, on) {
        const ids = new Set((field.getAttribute("aria-describedby") || "").split(/\s+/).filter(Boolean));
        if (on) ids.add(line.id); else ids.delete(line.id);
        if (ids.size) field.setAttribute("aria-describedby", [...ids].join(" ")); else field.removeAttribute("aria-describedby");
    }

    // message: the error; empty takes it away and brings the field's hint back.
    function setFieldError(field, message) {
        if (!field) return;
        const line = lineOf(field, Boolean(message));
        field.classList.remove("input-validation-error");
        if (message) field.setAttribute("aria-invalid", "true"); else field.removeAttribute("aria-invalid");
        if (!line) return;
        const text = message || field.pmHint || "";
        line.textContent = text;
        line.hidden = !text;
        line.classList.remove("field-validation-valid", "field-validation-error");
        line.classList.toggle("is-error", Boolean(message));
        line.classList.toggle("is-info", !message && Boolean(text));
        describe(field, line, Boolean(text));
    }

    function checkField(field) {
        const message = problem(field);
        setFieldError(field, message);
        field.classList.toggle("is-valid", !message && field.willValidate && isText(field) && Boolean(field.value.trim()));
        return !message;
    }

    function fieldsOf(scope) {
        const all = scope.tagName === "FORM" ? [...scope.elements].filter(x => x.matches(Fields)) : [...scope.querySelectorAll(Fields)];
        const radios = new Set();
        return all.filter(field => {
            if (!shown(field)) return false;
            if (field.type !== "radio") return true;
            if (radios.has(field.name)) return false;
            radios.add(field.name);
            return true;
        });
    }

    function summary(count) {
        return count === 1 ? "Ispravite označeno polje." : `Ispravite označena polja (${count}).`;
    }

    // Checks a form (or any part of a page); marks the wrong fields, focuses the first, shows a toast.
    function check(scope, { toast = true } = {}) {
        const wrong = fieldsOf(scope).filter(field => !checkField(field));
        if (wrong.length) {
            wrong[0].focus();
            if (toast) root.toast?.warning({ title: "Proverite unos", text: summary(wrong.length) });
        }
        return wrong.length === 0;
    }

    function clear(scope) {
        const all = scope.tagName === "FORM" ? [...scope.elements].filter(x => x.matches(Fields)) : scope.querySelectorAll(Fields);
        all.forEach(field => {
            setFieldError(field, "");
            field.classList.remove("is-valid");
        });
    }

    // errors: { "Input.City": ["..."] }, from ModelState or an API's ValidationProblemDetails.
    // Returns the messages that belong to no visible field.
    function showErrors(errors, scope = document) {
        const rest = [];
        let first = null;
        Object.entries(errors || {}).forEach(([key, messages]) => {
            const wanted = key.toLowerCase();
            const field = wanted && [...scope.querySelectorAll(Fields)].find(x =>
                x.name.toLowerCase() === wanted || !x.name.includes(".") && x.name.toLowerCase() === wanted.split(".").pop());
            if (field && shown(field)) {
                setFieldError(field, messages[0]);
                first = first || field;
            } else {
                rest.push(...messages);
            }
        });
        first?.focus();
        return { rest, marked: first !== null };
    }

    // ---- Every form of the page ----

    // Runs before the page's own submit handlers and before the data-confirm question.
    document.addEventListener("submit", event => {
        const form = event.target;
        if (form.method === "dialog" || form.dataset.validate === "own" || event.submitter?.formNoValidate) return;
        if (check(form)) return;
        event.preventDefault();
        event.stopImmediatePropagation();
    }, true);

    // A form without novalidate: the browser stops it first, with its own bubble in the browser's language.
    let stopped = null;
    document.addEventListener("invalid", event => {
        event.preventDefault();
        const form = event.target.form;
        if (!form || stopped) return;
        stopped = form;
        queueMicrotask(() => {
            stopped = null;
            check(form);
        });
    }, true);

    // Leaving a field checks it. While the mouse is down the check waits: a message appearing above
    // a button would move the button away before the click lands on it.
    let pressed = false;
    let waiting = null;
    const settle = () => {
        pressed = false;
        const field = waiting;
        waiting = null;
        if (field) window.setTimeout(() => { if (field.isConnected && shown(field)) checkField(field); });
    };
    document.addEventListener("pointerdown", () => { pressed = true; }, true);
    document.addEventListener("pointerup", settle, true);
    document.addEventListener("pointercancel", settle, true);

    const isFilter = form => form.method === "dialog" || form.getAttribute("method")?.toLowerCase() === "get";
    const checked = field => field?.matches?.(Fields) && field.form && !isFilter(field.form);
    document.addEventListener("focusout", event => {
        const field = event.target;
        // An empty field that was only passed through is not an error yet.
        if (!checked(field) || !field.value && !field.pmTouched) return;
        if (pressed) waiting = field; else checkField(field);
    });
    document.addEventListener("input", event => {
        const field = event.target;
        if (!checked(field)) return;
        field.pmTouched = true;
        field.classList.remove("is-valid");
        // While typing only take the error away, or keep it up to date; a new one waits for leaving the field.
        if (field.getAttribute("aria-invalid") === "true") checkField(field);
    });
    document.addEventListener("change", event => {
        if (checked(event.target) && !isText(event.target)) checkField(event.target);
    });
    document.addEventListener("reset", event => window.setTimeout(() => clear(event.target)));

    // ---- On load: required marks, hints and the server's errors ----

    function hintFor(field) {
        if (!isText(field) || field.readOnly || field.disabled) return "";
        const data = field.dataset;
        if (data.info) return data.info;
        // The page already explains this field.
        const box = field.closest(".vehicle-field, .pm-field");
        if (!box || box.querySelector("small, .pm-help, .pm-field-hint")) return "";
        if (data.valRegexPattern) return serbian(data.valRegex, "");
        if (field.type === "number" && field.min !== "" && field.max !== "") return rangeText(field.min, field.max, decimal);
        const size = lengths(field);
        return size.min > 1 ? lengthText(size) : "";
    }

    function markRequired(field) {
        const explicit = field.dataset.valRequired && field.dataset.valRequired !== ImplicitRequired;
        if (!field.required && !explicit || ["checkbox", "radio"].includes(field.type) || field.closest(".pm-auth-page")) return;
        field.setAttribute("aria-required", "true");
        const label = field.labels?.[0];
        if (!label || label.textContent.includes("*")) return;
        (label.contains(field) ? label.querySelector("span") || label : label).classList.add("pm-required");
    }

    function prepare() {
        document.querySelectorAll("form").forEach(form => {
            if (isFilter(form)) return;
            [...form.elements].filter(x => x.matches(Fields)).forEach(field => {
                markRequired(field);
                field.pmHint = hintFor(field);
                if (field.pmHint && field.getAttribute("aria-invalid") !== "true") {
                    lineOf(field, true);
                    setFieldError(field, "");
                }
            });
        });

        const source = document.getElementById("pmModelErrors");
        if (!source) return;
        const { rest, marked } = showErrors(JSON.parse(source.textContent));
        // The page may say the same message in a toast of its own.
        const said = [...document.querySelectorAll("[data-server-toast]")].map(x => x.textContent.trim());
        [...new Set(rest)].filter(x => x && !said.includes(x)).forEach(x => root.toast?.error(x));
        if (marked) root.toast?.warning({ title: "Proverite unos", text: "Ispravite označena polja." });
    }

    if (document.readyState === "complete") prepare();
    else document.addEventListener("DOMContentLoaded", prepare);

    root.validation = {
        required(value) { return String(value ?? "").trim().length > 0; },
        lat(value) { const n = Number(value); return Number.isFinite(n) && n >= -90 && n <= 90; },
        lon(value) { const n = Number(value); return Number.isFinite(n) && n >= -180 && n <= 180; },
        setFieldError,
        check,
        clear,
        showErrors,
    };
})();
