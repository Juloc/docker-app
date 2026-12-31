#!/usr/bin/env node
// Makes the icon files of a picture of the family from its one icon.svg (decisions 843 and 1173): the tile of glass behind it, the full tile a phone cuts to its own shape, and the small pictures for a browser's tab,
// where the picture stands alone and as large as it goes (on a tile it was 8 of 16 px).
//
//   node tools/icon-set.mjs <id>...              the whole set of src/Base.Web/AppIcons/<id>
//   node tools/icon-set.mjs --tab <id>...        only favicon.svg, favicon-32.png and favicon.ico
//
// CHROMIUM names the browser (default: chromium). A set whose picture is dark by nature (finance) keeps a tile in its two tab files that cannot follow a dark window (the png and the ico).
import { execFileSync } from 'node:child_process';
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

const args = process.argv.slice(2);
const tabOnly = args[0] === '--tab';
const ids = tabOnly ? args.slice(1) : args;
if (ids.length === 0) { console.error('usage: icon-set.mjs [--tab] <id>...'); process.exit(2); }
const sets = join(import.meta.dirname, '../src/Base.Web/AppIcons');
const tileInTab = new Set(['finance']);

// runs a script in a page and takes what it puts into the body
function inBrowser(script) {
  const dir = mkdtempSync(join(tmpdir(), 'icon-set-'));
  try {
    writeFileSync(join(dir, 'p.html'), `<!doctype html><meta charset=utf-8><body><script type=module>${script}</script>`);
    const dom = execFileSync(process.env.CHROMIUM ?? 'chromium', ['--headless=new', '--no-sandbox', '--disable-gpu', `--user-data-dir=${dir}/profile`, '--virtual-time-budget=20000', '--dump-dom', `file://${dir}/p.html`],
      { encoding: 'utf8', maxBuffer: 1 << 28, stdio: ['ignore', 'pipe', 'ignore'] });
    const found = /<pre>(.*?)<\/pre>/s.exec(dom);
    if (!found) throw new Error('the browser drew nothing');
    return JSON.parse(found[1]);
  } finally { rmSync(dir, { recursive: true, force: true }); }
}
const drawing = `
  const load = (svg) => new Promise((ok, no) => { const i = new Image(); i.onload = () => ok(i); i.onerror = no; i.src = 'data:image/svg+xml,' + encodeURIComponent(svg); });
  const draw = async (svg, size) => { const c = document.createElement('canvas'); c.width = c.height = size; const x = c.getContext('2d'); x.drawImage(await load(svg), 0, 0, size, size); return [c, x]; };
  const say = (what) => { const p = document.createElement('pre'); p.textContent = JSON.stringify(what); document.body.append(p); };`;

// where the picture stands in its own drawing, without its faint shadow: a square round it
function boxes(pictures) {
  return inBrowser(`${drawing}
    const out = [];
    for (const svg of ${JSON.stringify(pictures).replaceAll("</", "<\\/")}) {
      const n = 640, [, x] = await draw(svg, n), d = x.getImageData(0, 0, n, n).data;
      let l = n, t = n, r = 0, b = 0;
      for (let y = 0; y < n; y++) for (let i = 0; i < n; i++) if (d[(y * n + i) * 4 + 3] > 150) { l = Math.min(l, i); r = Math.max(r, i + 1); t = Math.min(t, y); b = Math.max(b, y + 1); }
      const k = 160 / n, side = Math.max(r - l, b - t) * k + 3;
      out.push([(l + r) / 2 * k - side / 2, (t + b) / 2 * k - side / 2, side, side].map((v) => +v.toFixed(2)));
    }
    say(out);`);
}
const inner = (svg, box, at) => svg.slice(svg.indexOf('<svg')).replace(/<svg\b[^>]*>/, (tag) => `<svg${/ id="[^"]*"/.exec(tag)?.[0] ?? ''} x="${at[0]}" y="${at[1]}" width="${at[2]}" height="${at[2]}" viewBox="${box.join(' ')}">`);
function alone(svg, box) { return svg.replace(/<svg\b[^>]*>/, (tag) => tag.replace(/ (width|height|viewBox)="[^"]*"/g, '').replace('<svg', `<svg viewBox="${box.join(' ')}"`)); }
function onTile(svg, full) {
  const shape = full ? '<rect id="tile" width="160" height="160"/>' : '<path id="tile" d="M57 1H103C146.12 1 159 13.88 159 57V103C159 146.12 146.12 159 103 159H57C13.88 159 1 146.12 1 103V57C1 13.88 13.88 1 57 1Z"/>';
  const k = full ? 0.884 : 0.92;
  const stops = (list) => list.map(([at, colour, opacity]) => `<stop offset="${at}" stop-color="${colour}"${opacity === undefined ? '' : ` stop-opacity="${opacity}"`}/>`).join('');
  return '<svg xmlns="http://www.w3.org/2000/svg" class="tiled" viewBox="0 0 160 160"><style>.tiled{--pt:#fff;--pm:#f5f6f7;--pl:#d6dce1;--pe:#b5bfc9}@media(prefers-color-scheme:dark){.tiled{--pt:#3a4147;--pm:#23282d;--pl:#171a1c;--pe:#0a0c0e}}</style>'
    + `<defs>${shape}<linearGradient id="tile-base" x1="0" x2=".38" y1="0" y2="1">${stops([[0, 'var(--pt)'], [0.49, 'var(--pm)'], [1, 'var(--pl)']])}</linearGradient>`
    + `<linearGradient id="tile-rim" x1="0" x2=".18" y1="0" y2="1">${stops([[0, '#fff', 0.53], [0.53, '#fff', 0.105], [1, '#fff', 0]])}</linearGradient>`
    + `<linearGradient id="tile-lip" x1="0" x2=".18" y1="0" y2="1">${stops([[0, '#fff', 0.24], [0.44, '#fff', 0.04], [1, 'var(--pe)', 0.74]])}</linearGradient></defs><use href="#tile" fill="url(#tile-base)"/>`
    + (full ? '' : '<use href="#tile" transform="translate(1.45 1.45) scale(.982)" stroke="url(#tile-lip)" stroke-width="2.8" fill="none"/><use href="#tile" transform="translate(.78 .78) scale(.99025)" stroke="url(#tile-rim)" stroke-width="1.45" fill="none"/>')
    + inner(svg, [0, 0, 160, 160], [80 - 80 * k, 80 - 80 * k, 160 * k]) + '</svg>\n';
}
// an .ico is a list of pictures; PNGs are allowed in it
function ico(pngs) {
  const head = Buffer.alloc(6 + 16 * pngs.length); head.writeUInt16LE(1, 2); head.writeUInt16LE(pngs.length, 4);
  let at = head.length;
  pngs.forEach(([size, data], i) => { const o = 6 + 16 * i; head[o] = size; head[o + 1] = size; head.writeUInt16LE(1, o + 4); head.writeUInt16LE(32, o + 6); head.writeUInt32LE(data.length, o + 8); head.writeUInt32LE(at, o + 12); at += data.length; });
  return Buffer.concat([head, ...pngs.map(([, data]) => data)]);
}

const pictures = ids.map((id) => readFileSync(join(sets, id, 'icon.svg'), 'utf8'));
const jobs = [];
boxes(pictures).forEach((box, i) => {
  const id = ids[i], svg = pictures[i], tab = alone(svg, box), small = tileInTab.has(id) ? onTile(svg, false) : tab;
  writeFileSync(join(sets, id, 'favicon.svg'), tab);
  for (const size of [16, 32, 48]) jobs.push([id, `tab-${size}`, small, size]);
  if (tabOnly) return;
  const full = onTile(svg, true), plain = onTile(svg, false);
  writeFileSync(join(sets, id, 'icon-maskable.svg'), full);
  jobs.push([id, 'icon-192.png', plain, 192], [id, 'icon-512.png', plain, 512], [id, 'icon-maskable-512.png', full, 512], [id, 'apple-touch-icon.png', full, 180]);
});
const drawn = inBrowser(`${drawing}
  const out = [];
  for (const [svg, size] of ${JSON.stringify(jobs.map(([, , svg, size]) => [svg, size])).replaceAll('</', '<\\/')}) out.push((await draw(svg, size))[0].toDataURL('image/png').split(',')[1]);
  say(out);`);
const tabs = new Map();
jobs.forEach(([id, name, , size], i) => {
  const data = Buffer.from(drawn[i], 'base64');
  if (!name.startsWith('tab-')) { writeFileSync(join(sets, id, name), data); return; }
  if (size === 32) writeFileSync(join(sets, id, 'favicon-32.png'), data);
  tabs.set(id, [...(tabs.get(id) ?? []), [size, data]]);
});
for (const [id, list] of tabs) writeFileSync(join(sets, id, 'favicon.ico'), ico(list));
console.log(`${ids.length} set(s) made: ${ids.join(' ')}`);
