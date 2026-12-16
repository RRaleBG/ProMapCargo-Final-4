#!/usr/bin/env node
// Assets of the native map (ProMapCargo.Mobile), made from the web map's own files:
//   glyphs.zip            label fonts (wwwroot/fonts) with Cyrillic letters drawn as Serbian Latin
//   sprite.png/.json      the icons of wwwroot/js/promap-map-icons.js + those of the drive (truck-*, the turn)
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
const out = path.join(root, 'ProMapCargo.Mobile', 'Resources', 'Raw', 'map');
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
// Icons of the drive: [width, height, svg]. Drawn at twice the size they have on the map.
const svg = (w, h, body) => [w, h, `<svg xmlns="http://www.w3.org/2000/svg" width="${w}" height="${h}" viewBox="0 0 ${w / 2} ${h / 2}">${body}</svg>`];
// A badge with a point below, so it is clear where the place is when the map is tilted.
// The edge and the glyph in the colour of the kind, on the map's dark green.
const badge = (color, glyph) => svg(96, 112, `<path d="M11 2h26a9 9 0 0 1 9 9v26a9 9 0 0 1-9 9h-7l-6 8-6-8h-7a9 9 0 0 1-9-9V11a9 9 0 0 1 9-9z"
 fill="#041b15" stroke="${color}" stroke-width="3"/><path transform="translate(8.4 8.4) scale(1.3)" d="${glyph}" fill="${color}" fill-rule="evenodd"/>`);
const pin = (color, inner) => svg(88, 112, `<path d="M22 2a19 19 0 0 0-19 19c0 14 19 33 19 33s19-19 19-33A19 19 0 0 0 22 2z" fill="${color}" stroke="#ffffff" stroke-width="3"/>${inner}`);
const GLYPH = {
  fuel: 'M19.8 7.2 16.1 3.5 15 4.6l2.1 2.1a2.5 2.5 0 0 0 .9 4.8c.4 0 .7-.1 1-.2v7.2a1 1 0 0 1-2 0V14a2 2 0 0 0-2-2h-1V5a2 2 0 0 0-2-2H6a2 2 0 0 0-2 2v16h10v-7.500h1.500v5a2.500 2.500 0 0 0 5 0V9c0-.7-.3-1.300-.7-1.800zM12 10H6V5h6z',
  parking: 'M6.500 3v18h4v-6H14a6 6 0 0 0 0-12zm4 4H14a2 2 0 0 1 0 4h-3.500z',
  truck: 'M1 5v12h2a3 3 0 0 0 6 0h6a3 3 0 0 0 6 0h2v-5l-3-4h-3V5zm16 4.500h2.500l2 2.500H17zM6 15.500a1.500 1.500 0 1 1 0 3 1.500 1.500 0 0 1 0-3zm12 0a1.500 1.500 0 1 1 0 3 1.500 1.500 0 0 1 0-3z',
  border: 'M2 6h20v5H2zm3 1.500L3.500 9.500h3L8 7.500zm6 0L9.500 9.500h3L14 7.500zm6 0-1.500 2h3l1.500-2zM4 12h2.500v8H4zm13.500 0H20v8h-2.500z',
  warehouse: 'M12 3 2 8v13h3.500v-9h13v9H22V8zM8 14h8v2.200H8zm0 4h8v2.500H8z',
  company: 'M4 21V3h10v6h6v12h-5v-4h-2v4zM7 6v2h2V6zm0 4v2h2v-2zm0 4v2h2v-2zm9-2v2h2v-2z',
};
const extra = {
  'truck-fuel': badge('#10b981', GLYPH.fuel),
  'truck-parking': badge('#38bdf8', GLYPH.parking),
  'truck-truckstop': badge('#fb7185', GLYPH.truck),
  'truck-border': badge('#facc15', GLYPH.border),
  'truck-warehouse': badge('#c084fc', GLYPH.warehouse),
  'truck-company': badge('#34d399', GLYPH.company),
  // Road signs as on the road: the number of a limit is written by the map.
  'truck-limit': svg(88, 88, '<circle cx="22" cy="22" r="18" fill="#ffffff" stroke="#dc2626" stroke-width="5"/><circle cx="22" cy="22" r="21" fill="none" stroke="#ffffff" stroke-width="1.500"/>'),
  'truck-ban': svg(88, 88, `<circle cx="22" cy="22" r="18" fill="#ffffff" stroke="#dc2626" stroke-width="5"/><circle cx="22" cy="22" r="21" fill="none" stroke="#ffffff" stroke-width="1.500"/><path transform="translate(10.500 10.500) scale(.96)" d="${GLYPH.truck}" fill="#111827" fill-rule="evenodd"/>`),
  'truck-finish': pin('#01120d', '<g transform="translate(12 11)"><rect width="20" height="20" rx="3" fill="#fff"/><path d="M0 0h5v5H0zm10 0h5v5h-5zM5 5h5v5H5zm10 0h5v5h-5zM0 10h5v5H0zm10 0h5v5h-5zM5 15h5v5H5zm10 0h5v5h-5z" fill="#01120d"/></g>'),
  'truck-target': svg(88, 88, '<circle cx="22" cy="22" r="19" fill="#10d990" fill-opacity=".25" stroke="#10d990" stroke-width="2.5"/><circle cx="22" cy="22" r="8" fill="#ffffff" stroke="#059669" stroke-width="3.5"/>'),
  // The end of the white line through the next turn; its point lies 14 px ahead of the middle.
  'promap-turn': svg(96, 96, '<path d="M24 6 42 32 24 26 6 32z" fill="#ffffff" stroke="#01120d" stroke-width="3" stroke-linejoin="round"/>'),
};

// The same pictures for the card of a tapped place (a picture of its own for each in the app).
const images = path.join(root, 'ProMapCargo.Mobile', 'Resources', 'Images');
const WARNING = '<path d="M22 4 41 38H3z" fill="#f59e0b" stroke="#ffffff" stroke-width="2.5" stroke-linejoin="round"/><path d="M20.500 15h3v12h-3zm0 14.500h3v3h-3z" fill="#111827"/>';
for (const [name, body] of Object.entries({
  fuel: extra['truck-fuel'], parking: extra['truck-parking'], truckstop: extra['truck-truckstop'], border: extra['truck-border'],
  warehouse: extra['truck-warehouse'], ban: extra['truck-ban'], pin: extra['truck-target'], warning: svg(88, 88, WARNING),
})) fs.writeFileSync(path.join(images, `place_${name}.svg`), body[2] + '\n');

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
  for (const [id, [w, h, svg]] of Object.entries(extra)) {
    const img = new Image(); img.src = 'data:image/svg+xml,' + encodeURIComponent(svg); await img.decode();
    all.push({ id, w, h, draw: (x, y) => ctx.drawImage(img, x, y) });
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
