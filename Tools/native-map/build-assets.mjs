#!/usr/bin/env node
// Assets of the native map (ProMapCargo.Mobile.Native), made from the web map's own files:
//   glyphs.zip            label fonts (wwwroot/fonts) with Cyrillic letters drawn as Serbian Latin
//   sprite.png/.json      the icons of wwwroot/js/promap-map-icons.js + the next-turn markers
// Run again after a change of the fonts or of the icons:
//   node Tools/native-map/build-assets.mjs
//
// Why the fonts: the web map rewrites the Cyrillic names inside every tile in JavaScript
// (promap-latin-tiles.js). MapLibre Native reads the tiles itself, so here the letters are
// replaced one step later, in the font: the glyph of "Љ" is the picture "Lj".
import { createRequire } from 'node:module';
import { execSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import zlib from 'node:zlib';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
const out = path.join(root, 'ProMapCargo.Mobile.Native', 'Resources', 'Raw', 'map');
fs.mkdirSync(out, { recursive: true });

// Folder in the zip -> font of wwwroot/fonts; the only two fonts the map styles use.
const FONTS = { regular: 'Noto Sans Regular', italic: 'Noto Sans Italic' };
// Latin, Greek, Cyrillic, Armenian, Hebrew, Arabic, Georgian, punctuation, arrows, symbols.
// The other ranges (mostly Chinese, 60 MB) are stored empty: a range that is missing would
// keep every label of that tile from being drawn.
const REAL = r => r < 0x0700 || r === 0x1000 || r === 0x1e00 || r === 0x1f00 || (r >= 0x2000 && r < 0x2700) || r >= 0xfb00;

// ---- the same letters as promap-latin-tiles.js (read from it, not copied) ----
const latinSource = fs.readFileSync(path.join(root, 'wwwroot/js/promap-latin-tiles.js'), 'utf8');
const win = {};
new Function('window', latinSource)(win);
const toLatin = win.ProMapLatinTiles.toLatin;

// ---- glyph protobuf ----
function read(bytes) {
  const fields = [];
  let p = 0;
  const varint = () => { let v = 0, s = 1, b; do { b = bytes[p++]; v += (b & 127) * s; s *= 128; } while (b & 128); return v; };
  while (p < bytes.length) {
    const tag = varint();
    if ((tag & 7) === 2) { const n = varint(); fields.push([tag >> 3, bytes.subarray(p, p + n)]); p += n; }
    else if ((tag & 7) === 0) fields.push([tag >> 3, varint()]);
    else throw new Error('wire type ' + (tag & 7));
  }
  return fields;
}
const vint = v => { const o = []; while (v > 127) { o.push((v % 128) | 128); v = Math.floor(v / 128); } o.push(v); return Buffer.from(o); };
const num = (f, v) => Buffer.concat([vint(f << 3), vint(v)]);
const bin = (f, b) => Buffer.concat([vint((f << 3) | 2), vint(b.length), b]);
const zig = v => (v >= 0 ? v * 2 : -v * 2 - 1);
const unzig = v => (v % 2 ? -(v + 1) / 2 : v / 2);

function parseRange(file) {
  const stack = read(fs.readFileSync(file)).find(([f]) => f === 1)[1];
  const glyphs = new Map();
  let name = '', range = '';
  for (const [f, v] of read(stack)) {
    if (f === 1) name = v.toString('utf8');
    else if (f === 2) range = v.toString('utf8');
    else if (f === 3) {
      const g = { id: 0, bitmap: Buffer.alloc(0), width: 0, height: 0, left: 0, top: 0, advance: 0 };
      for (const [k, x] of read(v)) {
        if (k === 1) g.id = x; else if (k === 2) g.bitmap = Buffer.from(x); else if (k === 3) g.width = x;
        else if (k === 4) g.height = x; else if (k === 5) g.left = unzig(x); else if (k === 6) g.top = unzig(x);
        else if (k === 7) g.advance = x;
      }
      glyphs.set(g.id, g);
    }
  }
  return { name, range, glyphs };
}

function writeRange({ name, range, glyphs }) {
  const parts = [bin(1, Buffer.from(name)), bin(2, Buffer.from(range))];
  for (const g of [...glyphs.values()].sort((a, b) => a.id - b.id)) {
    const f = [num(1, g.id)];
    if (g.bitmap.length) f.push(bin(2, g.bitmap));
    f.push(num(3, g.width), num(4, g.height), num(5, zig(g.left)), num(6, zig(g.top)), num(7, g.advance));
    parts.push(bin(3, Buffer.concat(f)));
  }
  return bin(1, Buffer.concat(parts));
}

// Several glyphs next to each other as one ("L" + "j"). Bitmaps carry a 3 px border.
const B = 3;
function join(id, glyphs) {
  if (!glyphs.length) return { id, bitmap: Buffer.alloc(0), width: 0, height: 0, left: 0, top: 0, advance: 0 };
  if (glyphs.length === 1) return { ...glyphs[0], id };
  let pen = 0;
  const placed = glyphs.map(g => { const x = pen + g.left; pen += g.advance; return { g, x }; });
  const x0 = Math.min(...placed.map(p => p.x)), x1 = Math.max(...placed.map(p => p.x + p.g.width));
  const top = Math.max(...glyphs.map(g => g.top)), bottom = Math.min(...glyphs.map(g => g.top - g.height));
  const width = x1 - x0, height = top - bottom, stride = width + 2 * B;
  const bitmap = Buffer.alloc(stride * (height + 2 * B));
  for (const { g, x } of placed) {
    const w = g.width + 2 * B, h = g.height + 2 * B;
    for (let r = 0; r < h; r++) for (let c = 0; c < w; c++) {
      const at = (r + top - g.top) * stride + c + x - x0;
      bitmap[at] = Math.max(bitmap[at], g.bitmap[r * w + c]);
    }
  }
  return { id, bitmap, width, height, left: x0, top, advance: pen };
}

// ---- zip (stored/deflated by node's zlib, no dependency) ----
function zip(files) {
  const local = [], central = [];
  let offset = 0;
  for (const [name, data] of files) {
    const n = Buffer.from(name), packed = zlib.deflateRawSync(data, { level: 9 }), crc = zlib.crc32(data);
    const head = Buffer.alloc(26);
    head.writeUInt16LE(20, 0); head.writeUInt16LE(0x0800, 2); head.writeUInt16LE(8, 4);
    head.writeUInt16LE(0, 6); head.writeUInt16LE(0x21, 8); // fixed date: the same input gives the same zip
    head.writeUInt32LE(crc, 10); head.writeUInt32LE(packed.length, 14); head.writeUInt32LE(data.length, 18);
    head.writeUInt16LE(n.length, 22);
    local.push(Buffer.from('PK\x03\x04', 'latin1'), head, n, packed);
    const tail = Buffer.alloc(14); tail.writeUInt32LE(offset, 10);
    central.push(Buffer.from('PK\x01\x02\x14\x00', 'latin1'), head, tail, n);
    offset += 30 + n.length + packed.length;
  }
  const dir = Buffer.concat(central), end = Buffer.alloc(22);
  end.write('PK\x05\x06', 0, 'latin1'); end.writeUInt16LE(files.length, 8); end.writeUInt16LE(files.length, 10);
  end.writeUInt32LE(dir.length, 12); end.writeUInt32LE(offset, 16);
  return Buffer.concat([...local, dir, end]);
}

const files = [];
for (const [folder, font] of Object.entries(FONTS)) {
  const dir = path.join(root, 'wwwroot/fonts', font);
  const load = start => parseRange(path.join(dir, `${start}-${start + 255}.pbf`));
  const latin = new Map([...load(0).glyphs, ...load(256).glyphs]);
  for (let start = 0; start < 65536; start += 256) {
    const range = `${start}-${start + 255}`, file = path.join(dir, `${range}.pbf`);
    let body;
    if (start === 0x0400) {
      const cyr = load(start);
      for (let id = 0x0400; id < 0x0500; id++) {
        const letter = String.fromCharCode(id), text = toLatin(letter);
        if (text === letter) continue;
        const parts = [...text].map(c => latin.get(c.codePointAt(0)));
        if (parts.some(g => !g)) throw new Error(`no Latin glyph for ${letter} -> ${text}`);
        cyr.glyphs.set(id, join(id, parts));
      }
      body = writeRange(cyr);
    } else body = REAL(start) && fs.existsSync(file) ? fs.readFileSync(file) : writeRange({ name: font, range, glyphs: new Map() });
    files.push([`${folder}/${range}.pbf`, body]);
  }
}
fs.writeFileSync(path.join(out, 'glyphs.zip'), zip(files));
console.log(`glyphs.zip: ${files.length} files, ${(fs.statSync(path.join(out, 'glyphs.zip')).size / 1e6).toFixed(2)} MB`);

// ---- sprite: the icon module drawn by a browser (system Edge/Chrome, as the run skill does) ----
function playwright() {
  const tries = [path.join(root, 'x.js')];
  try { const g = execSync('npm root -g', { encoding: 'utf8' }).trim(); tries.push(path.join(g, '@playwright/mcp/x.js'), path.join(g, 'x.js')); } catch { /* no npm */ }
  for (const t of tries) { try { return createRequire(t)('playwright'); } catch { /* next */ } }
  throw new Error('playwright not found: npm i -g @playwright/mcp');
}
const turn = (fill, border, arrow) => `<svg xmlns="http://www.w3.org/2000/svg" width="112" height="112" viewBox="0 0 56 56">
<circle cx="28" cy="28" r="28" fill="#10b981" fill-opacity=".28"/><circle cx="28" cy="28" r="20.5" fill="${fill}" stroke="${border}" stroke-width="3"/>
<g transform="translate(15 15) scale(1.0833)"><path d="${arrow}" fill="#031712"/></g></svg>`;
const ARROW = 'M12 3 5 11h4.5v10h5V11H19z';
const extra = { 'promap-turn': turn('#10b981', '#ecfdf5', ARROW), 'promap-arrive': turn('#ecfdf5', '#10b981', ARROW) };

let browser;
for (const channel of [undefined, 'msedge', 'chrome']) {
  try { browser = await playwright().chromium.launch({ headless: true, channel }); break; } catch (e) { if (channel === 'chrome') throw e; }
}
const page = await browser.newPage();
await page.addScriptTag({ path: path.join(root, 'wwwroot/js/promap-map-icons.js') });
const sheet = await page.evaluate(async extra => {
  const images = new Map();
  const map = { hasImage: id => images.has(id), addImage: (id, data) => images.set(id, data), on() {}, off() {}, isStyleLoaded: () => true };
  await window.ProMapMapIcons.init(map);
  const canvas = document.createElement('canvas'), ctx = canvas.getContext('2d');
  const all = [...images].map(([id, d]) => ({ id, w: d.width, h: d.height, draw: (x, y) => ctx.putImageData(d, x, y) }));
  for (const [id, svg] of Object.entries(extra)) {
    const img = new Image(); img.src = 'data:image/svg+xml,' + encodeURIComponent(svg); await img.decode();
    all.push({ id, w: 112, h: 112, draw: (x, y) => ctx.drawImage(img, x, y) });
  }
  const columns = 5; canvas.width = columns * 128; canvas.height = Math.ceil(all.length / columns) * 128;
  const index = {};
  all.forEach((s, i) => { const x = (i % columns) * 128, y = Math.floor(i / columns) * 128; s.draw(x, y); index[s.id] = { x, y, width: s.w, height: s.h, pixelRatio: 2 }; });
  return { index, png: canvas.toDataURL('image/png').split(',')[1] };
}, extra);
await browser.close();
fs.writeFileSync(path.join(out, 'sprite.json'), JSON.stringify(sheet.index, null, 1) + '\n');
fs.writeFileSync(path.join(out, 'sprite.png'), Buffer.from(sheet.png, 'base64'));
console.log(`sprite: ${Object.keys(sheet.index).length} icons`);
