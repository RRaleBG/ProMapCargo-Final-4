---
applyTo: "**/*.cshtml,**/*.css,**/*.js,**/*.razor"
---

# Design Standards (ProMap Cargo)

Follow these design system and UI standards across all web views, components, and scripts:

## Semantic HTML & Accessibility
- Use semantic HTML elements (`<header>`, `<nav>`, `<main>`, `<section>`, `<article>`, `<aside>`, `<footer>`) instead of generic `<div>` wrappers.
- Ensure all interactive elements (`<a>`, `<button>`, `<input>`, `<select>`, custom controls) have visible `:focus-visible` indicators and keyboard navigation support.
- Maintain a minimum touch target size of `44x44px` for interactive controls (especially table actions, icon buttons, and mobile/driver screens).
- Provide descriptive `aria-label` attributes for icon-only buttons and status indicators.

## CSS Architecture & Design Tokens
- Use `wwwroot/css/tokens.css` as the single source of truth for colors, spacing, radii, shadows, and typography scale — never hardcode hex colors or magic pixel values when a token exists.
- Keep styles within the canonical ProMap CSS system (`wwwroot/css/promap.css` or modular partials imported into it); do not add page-specific `.css` files, inline `style="..."` attributes, or Tailwind utility classes.
- Support both dark (`promap-dark3`) and day (`promap-day`) themes through CSS custom properties without breaking map/UI contrast.

## CSP & JavaScript Hygiene
- Do not write inline event handlers (`onclick`, `onchange`, `onload`, etc.) or inline `<script>` blocks in Razor views (required for strict Content Security Policy).
- Bind DOM events in external JS modules using `addEventListener` and `data-*` attributes.

## Responsive & Mobile-First Layout
- Build mobile-first (`390px` baseline) and verify layouts up to desktop command-center width (`1500px+`), preventing page-wide horizontal overflow (`overflow-x`).
- Collapse multi-column grid layouts (such as dispatch, trip, and finance sidebars) into single-column stacks below `900px`.
- Follow the project's typography scale (`tokens.css`) for headings, tabular numbers (`font-variant-numeric: tabular-nums` for prices, km, ETA, and coordinates), and body text.
