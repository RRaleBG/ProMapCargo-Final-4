#!/usr/bin/env node
// ProMap Cargo web driver: headless Chromium (Playwright) against the running API/web UI.
// Usage (from the repo root):
//   node .claude/skills/run-promapcargo/driver.mjs <command> [args]
// Commands:
//   health                         GET /health (no browser)
//   login [email] [password]       sign in through /login, save the session (default dev admin)
//   shot <path> [name]             open <path> signed in, screenshot to out/<name>.png, report errors
//   do <path> <name> <step>...     open <path>, run steps, screenshot. Steps:
//                                    click=<selector>  fill=<selector>=<value>  press=<key>
//                                    wait=<ms>  waitfor=<selector>  goto=<path>  js=<expression>
//   eval <path> <js-expression>    open <path>, print the JSON result of the expression
//   fetch <path>                   GET <path> with the saved session cookie, print status + body head
// Env: PROMAP_URL (default http://localhost:8080), PROMAP_OUT (default <skill>/out), HEADED=1, PROMAP_VIEWPORT=390x844
import { createRequire } from 'node:module';
import { execSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const BASE = (process.env.PROMAP_URL || 'http://localhost:8080').replace(/\/$/, '');
const OUT = process.env.PROMAP_OUT || path.join(here, 'out');
const STATE = path.join(OUT, 'state.json');
fs.mkdirSync(OUT, { recursive: true });

// Playwright is not a repo dependency. Resolve it locally first, then from the global
// @playwright/mcp install (which bundles playwright), then a global playwright.
function loadPlaywright() {
  const tries = [path.join(here, 'x.js')];
  try {
    const g = execSync('npm root -g', { encoding: 'utf8' }).trim();
    tries.push(path.join(g, '@playwright', 'mcp', 'x.js'), path.join(g, 'x.js'));
  } catch { /* npm missing */ }
  for (const t of tries) {
    try { return createRequire(t)('playwright'); } catch { /* next */ }
  }
  console.error('playwright not found: npm i -g @playwright/mcp (bundles playwright), then npx playwright install chromium');
  process.exit(2);
}

const [cmd, ...args] = process.argv.slice(2);
const url = p => (/^https?:/.test(p) ? p : BASE + (p.startsWith('/') ? p : '/' + p));

async function withPage(fn, { needState = true } = {}) {
  const { chromium } = loadPlaywright();
  // The bundled playwright pins one Chromium build that may not be in the ms-playwright cache;
  // fall back to the system Edge / Chrome instead of downloading. PROMAP_BROWSER forces a channel.
  const channels = process.env.PROMAP_BROWSER ? [process.env.PROMAP_BROWSER] : [undefined, 'msedge', 'chrome'];
  let browser, lastErr;
  for (const channel of channels) {
    try { browser = await chromium.launch({ headless: !process.env.HEADED, channel }); break; }
    catch (e) { lastErr = e; }
  }
  if (!browser) throw lastErr;
  const ctx = await browser.newContext({
    viewport: process.env.PROMAP_VIEWPORT ? { width: +process.env.PROMAP_VIEWPORT.split('x')[0], height: +process.env.PROMAP_VIEWPORT.split('x')[1] } : { width: 1440, height: 900 },
    locale: 'sr-RS',
    // PROMAP_UA: another user agent, e.g. an Android phone (app install popup).
    ...(process.env.PROMAP_UA ? { userAgent: process.env.PROMAP_UA, isMobile: true, hasTouch: true } : {}),
    storageState: needState && fs.existsSync(STATE) ? STATE : undefined,
  });
  const page = await ctx.newPage();
  const errors = [];
  page.on('console', m => { if (m.type() === 'error') errors.push('console: ' + m.text().slice(0, 300)); });
  page.on('pageerror', e => errors.push('pageerror: ' + String(e.message).slice(0, 300)));
  page.on('response', r => { if (r.status() >= 400) errors.push(`http ${r.status()} ${r.url()}`); });
  try { return await fn(page, ctx, errors); } finally { await browser.close(); }
}

async function open(page, p) {
  await page.goto(url(p), { waitUntil: 'domcontentloaded', timeout: 60000 });
  await page.waitForLoadState('networkidle', { timeout: 20000 }).catch(() => {}); // maps keep streaming tiles
}

async function report(page, errors, name) {
  const file = path.join(OUT, `${name}.png`);
  await page.screenshot({ path: file, fullPage: false });
  const finalUrl = page.url();
  console.log(JSON.stringify({
    url: finalUrl,
    title: await page.title(),
    h1: (await page.locator('h1').first().textContent({ timeout: 1000 }).catch(() => null))?.trim() ?? null,
    signedOut: /^\/(login|account\/loginwith2fa)/i.test(new URL(finalUrl).pathname), // redirected to sign-in
    screenshot: file,
    errors,
  }, null, 2));
}

async function runStep(page, step) {
  const [kind, ...rest] = step.split('=');
  const val = rest.join('=');
  switch (kind) {
    case 'click': await page.locator(val).first().click({ timeout: 15000 }); break;
    case 'fill': { const i = val.lastIndexOf('='); await page.locator(val.slice(0, i)).first().fill(val.slice(i + 1)); break; }
    case 'press': await page.keyboard.press(val); break;
    case 'wait': await page.waitForTimeout(Number(val)); break;
    case 'waitfor': await page.locator(val).first().waitFor({ timeout: 20000 }); break;
    case 'goto': await open(page, val); break;
    case 'js': await page.evaluate(val); break;
    default: throw new Error('unknown step: ' + step);
  }
  await page.waitForLoadState('networkidle', { timeout: 10000 }).catch(() => {});
}

switch (cmd) {
  case 'health': {
    const r = await fetch(url('/health')).catch(e => ({ status: 'down', text: async () => e.message }));
    console.log(r.status, (await r.text()).slice(0, 300));
    process.exitCode = r.status === 200 ? 0 : 1; // process.exit() here trips a libuv assert on Windows
    break;
  }
  case 'login': {
    const [email = 'admin@admin.com', password = 'Admin123!'] = args;
    await withPage(async (page, ctx, errors) => {
      await open(page, '/login');
      await page.fill('#email', email);
      await page.fill('#password', password);
      await page.check('input[name="Input.RememberMe"]', { force: true }).catch(() => {});
      await Promise.all([page.waitForLoadState('domcontentloaded'), page.click('button[type=submit]')]);
      await page.waitForLoadState('networkidle', { timeout: 20000 }).catch(() => {});
      const onAuth = () => /^\/(login|account\/loginwith2fa)/i.test(new URL(page.url()).pathname);
      if (/loginwith2fa/i.test(page.url())) {
        // Authenticator (TOTP) 2FA. Never read the secret from the DB: take a code from the
        // human (env) or let them type it in a headed window. RememberMachine skips 2FA next time.
        await page.check('input[name="RememberMachine"]', { force: true }).catch(() => {});
        if (process.env.PROMAP_2FA_CODE) {
          await page.fill('#code', process.env.PROMAP_2FA_CODE);
          await Promise.all([page.waitForLoadState('domcontentloaded'), page.click('button[type=submit]')]);
        } else if (process.env.HEADED) {
          console.error('2FA: type the authenticator code in the browser window (waiting up to 5 min)...');
          await page.waitForURL(u => !/^\/(login|account\/loginwith2fa)/i.test(u.pathname), { timeout: 300000 }).catch(() => {});
        } else {
          console.error('2FA required: rerun with PROMAP_2FA_CODE=<6 digits> or HEADED=1 to type it yourself.');
        }
        await page.waitForLoadState('networkidle', { timeout: 20000 }).catch(() => {});
      }
      const ok = !onAuth();
      if (ok) await ctx.storageState({ path: STATE });
      await report(page, errors, 'login');
      console.log(ok ? `signed in, session saved to ${STATE}` : 'LOGIN FAILED (still on /login)');
      process.exitCode = ok ? 0 : 1;
    }, { needState: false });
    break;
  }
  case 'shot': {
    const [p = '/', name = 'shot'] = args;
    await withPage(async (page, _ctx, errors) => { await open(page, p); await report(page, errors, name); });
    break;
  }
  case 'do': {
    const [p, name, ...steps] = args;
    await withPage(async (page, _ctx, errors) => {
      await open(page, p);
      for (const s of steps) { console.error('step', s); await runStep(page, s); }
      await report(page, errors, name || 'do');
    });
    break;
  }
  case 'sweep': {
    // sweep <WxH> <path>...  every page at one viewport: screenshot, errors, horizontal overflow,
    // visible English words (UI must be Serbian). Prints one JSON line per page.
    const [size, ...paths] = args;
    const [w, h] = size.split('x').map(Number);
    await withPage(async (page, _ctx, errors) => {
      await page.setViewportSize({ width: w, height: h });
      for (const p of paths) {
        errors.length = 0;
        await open(page, p).catch(e => errors.push('goto: ' + e.message.split('\n')[0]));
        await page.waitForTimeout(800);
        const name = `sweep-${w}-` + (p.replace(/[^a-z0-9]+/gi, '_').replace(/^_|_$/g, '') || 'root');
        await page.screenshot({ path: path.join(OUT, name + '.png') });
        const info = await page.evaluate(() => {
          const vw = document.documentElement.clientWidth;
          const wide = [...document.querySelectorAll('body *')].filter(el => {
            const r = el.getBoundingClientRect(); const cs = getComputedStyle(el);
            return r.width > 0 && r.right > vw + 2 && cs.position !== 'fixed' && !el.closest('[class*=map],canvas,.leaflet-container,.maplibregl-map,[style*="overflow"]');
          }).slice(0, 4).map(el => el.tagName.toLowerCase() + (el.id ? '#' + el.id : '') + (el.className && typeof el.className === 'string' ? '.' + el.className.trim().split(/\s+/).slice(0, 2).join('.') : '') + ` (right ${Math.round(el.getBoundingClientRect().right)})`);
          const text = document.body.innerText;
          const english = [...new Set((text.match(/\b(Loading|Save|Cancel|Delete|Edit|Submit|Search|Error|Close|Back|Next|Previous|Settings|Details|Status|Name|Date|Total|Actions?|No data|Unknown|undefined|null|NaN|Invalid Date)\b/g) || []))];
          return { overflowX: document.documentElement.scrollWidth - vw, wide, english };
        });
        console.log(JSON.stringify({ path: p, url: page.url().replace(/^https?:\/\/[^/]+/, ''), title: await page.title(), errors: [...errors], ...info }));
      }
    });
    break;
  }
  case 'eval': {
    const [p, expr] = args;
    await withPage(async page => {
      await open(page, p);
      console.log(JSON.stringify(await page.evaluate(expr), null, 2));
    });
    break;
  }
  case 'fetch': {
    const [p] = args;
    await withPage(async (_page, ctx) => {
      const r = await ctx.request.get(url(p), { maxRedirects: 0 });
      console.log(r.status(), r.headers()['content-type'] || '', r.headers()['location'] || '');
      console.log((await r.text()).slice(0, 1500));
    });
    break;
  }
  default:
    console.log(fs.readFileSync(fileURLToPath(import.meta.url), 'utf8').split('\n').slice(1, 16).join('\n'));
    process.exit(cmd ? 1 : 0);
}
