// The DOM side of the free grid (decision 900, the owner, 22 Dec): the wall of the desktop (DeskIcons.js, Widgets.js) and the pages of a phone's home (Home.js) move, size and place their items the same way, through here. The rules are DeskGrid.js (pure).
//   An item is an element of the grid: an app tile (a.tl[data-app]), a folder (button.folder[data-key]) or a widget tile (.wg[data-widget]). Where the person wants it is read once from what the server wrote (the classes ic-c, ic-r, ic-w, ic-h, data-p;
//   a widget's .wg-meta) and kept in <wanted>; what is SHOWN (style.gridColumn and gridRow, set through the style object) is the settled arrangement for the screen it is on (items with no cell, or none that fit, get the default one).
//   An "area" tells where the cells are: { cols, rows, pages, stride, at(p, grab) -> {page, col, row}, rect(page, col, row, w, h) -> viewport box }; the wall's is wallArea(), the phone's comes from Home.js.
//   moveOnGrid(e, ...) carries one item by the pointer: a white-glass box shows where it lands, the others slide away live with the result of place() (FLIP), the drop keeps the layout (saveGrid: every item, kind "icons").
import { dragGesture } from './Drag.js';
import { place, settle, clamp } from './DeskGrid.js';

export const CELL = 96;                // px of a cell on the wall
export const COLS = 32, ROWS = 24;     // the grid the server accepts (DeskRules.IconCols, IconRows)
const EASE = { duration: 200, easing: 'cubic-bezier(.2,.8,.2,1)' };

const wanted = new WeakMap();          // element -> {page, col, row, w, h}: what the person has (null col: none yet)
const SELECTOR = ':scope > a.tl[data-app], :scope > button.folder[data-key], :scope > .d-widgets > .wg[data-widget], :scope > .wg[data-widget]';
const PHONE = ':scope > b-context.d-tile, :scope > button.folder[data-key], :scope > .l-widgets > .wg[data-widget]';
const tileOf = (el) => el.matches('b-context') ? el.querySelector('a.tl[data-app]') ?? el : el;

/** The items of a phone's home grid: the app units (a tile with its menu), the folders and the widget tiles. */
export const phoneEls = (container) => container ? [...container.querySelectorAll(PHONE)] : [];

/** The items of a grid container, in the document's order. */
export const gridEls = (container) => [...container.querySelectorAll(SELECTOR)];

const num = (el, re) => { for (const c of el.classList) { const m = re.exec(c); if (m) return +m[1]; } return null; };

/** What the server wrote for an element: its cells, size and page. */
function read(el) {
  if (wanted.has(el)) return wanted.get(el);
  const meta = el.querySelector?.('.wg-meta')?.dataset ?? {};
  const [mw, mh] = (meta.cells ?? '').split('x').map(Number);
  const t = tileOf(el);
  const v = {
    page: +(t.dataset.p ?? meta.p ?? 0) || 0,
    col: num(t, /^ic-c(\d+)$/), row: num(t, /^ic-r(\d+)$/),
    w: num(t, /^ic-w(\d+)$/) ?? (mw || 1), h: num(t, /^ic-h(\d+)$/) ?? (mh || 1),
  };
  wanted.set(el, v);
  return v;
}

/** The identity of an element in the person's layout: what the server's DeskIcon calls app, widget and kind. */
export function identity(el) {
  if (el.matches('.wg')) { const m = el.querySelector('.wg-meta')?.dataset ?? {}; return { id: el.dataset.widget, kind: 'widget', app: m.app, widget: m.wid }; }
  if (el.matches('button.folder')) return { id: el.dataset.key, kind: 'folder', app: el.dataset.key };
  const app = tileOf(el).dataset.app;
  return { id: app, kind: 'app', app };
}

/** The items for DeskGrid.js: the wanted cells of each element. */
export const itemsOf = (els) => els.map((el) => ({ ...identity(el), ...read(el), el }));

/** Keeps a layout as what the person wants (after a drop). */
export function keep(list) { for (const i of list) wanted.set(i.el, { page: i.page, col: i.col, row: i.row, w: i.w, h: i.h }); }

/** The settled arrangement of the elements for this screen: the person's cells where they fit, the default elsewhere. */
export function arrange(els, area, phone) {
  return settle(itemsOf(els), area.cols, area.rows, area.pages, phone);
}

/** Puts the items in their cells (the style object; a column of a phone counts the pages before it) and, with <animate>, slides each from where it was (FLIP). An element with no place is hidden by <hidden>. */
export function show(els, list, area, { animate = false, skip = null, before = null } = {}) {
  area.sync?.(list);
  const was = before ?? new Map(animate ? els.map((el) => [el, el.getBoundingClientRect()]) : []);
  const at = new Map(list.map((i) => [i.el, i]));
  for (const el of els) {
    const i = at.get(el);
    el.hidden = !i;
    if (!i) continue;
    el.style.gridColumn = `${i.page * area.stride + i.col + 1} / span ${i.w}`;
    el.style.gridRow = `${i.row + 1} / span ${i.h}`;
    el.dataset.page = String(i.page);
  }
  if (!animate) return;
  for (const el of els) {
    if (el === skip || !at.has(el) || !was.has(el)) continue;
    const a = was.get(el), b = el.getBoundingClientRect();
    if (a.left === b.left && a.top === b.top && a.width === b.width && a.height === b.height) continue;
    el.animate([{ translate: `${a.left - b.left}px ${a.top - b.top}px`, scale: `${a.width / b.width} ${a.height / b.height}`, transformOrigin: '0 0' }, { translate: '0 0', scale: '1 1', transformOrigin: '0 0' }], EASE);
  }
}

/** The body of the save: every item with its cells, size and page. */
export const payload = (list) => list.map((i) => {
  const o = { app: i.app, col: i.col, row: i.row };
  if (i.widget) o.widget = i.widget;
  if (i.w > 1) o.w = i.w;
  if (i.h > 1) o.h = i.h;
  if (i.page > 0) o.page = i.page;
  return o;
});

/** Saves the layout of this device (kind "icons"); a failed save shows the page as the server has it. */
export async function saveGrid(url, list) {
  if (!url) return;
  try {
    const r = await fetch(url, { method: 'POST', credentials: 'same-origin', headers: { 'Content-Type': 'application/json', 'X-Base': '1' }, body: JSON.stringify({ kind: 'icons', icons: payload(list) }) });
    if (!r.ok) location.reload();
  } catch { location.reload(); }
}

/** The wall's cells: 96 px, as many as fit (at most 32 by 24); the stylesheet centres the columns in the container, so the first one starts half the rest in from its left edge. */
export function wallArea(container) {
  const box = container.getBoundingClientRect();
  const fit = Math.max(1, Math.floor(box.width / CELL));
  const r = { left: box.left + Math.max(0, (box.width - fit * CELL) / 2), top: box.top, width: box.width, height: box.height };
  const cols = Math.max(1, Math.min(COLS, Math.floor(r.width / CELL))), rows = Math.max(1, Math.min(ROWS, Math.floor(r.height / CELL)));
  return {
    cols, rows, pages: 1, stride: 0, cw: CELL, ch: CELL,
    at: (p, grab) => ({ page: 0, col: Math.round((p.x - grab.x - r.left) / CELL), row: Math.round((p.y - grab.y - r.top) / CELL) }),
    rect: (page, col, row, w, h) => ({ left: r.left + col * CELL, top: r.top + row * CELL, width: w * CELL, height: h * CELL }),
  };
}

let marker = null;
/** The white-glass box that shows where the item lands (null: none); <label> is the size, shown in the box while sizing. */
export function showBox(box, label = '') {
  if (!box) { marker?.remove(); marker = null; return; }
  if (!marker) { marker = document.createElement('div'); marker.className = 'd-cell'; marker.append(document.createElement('span')); document.body.append(marker); }
  Object.assign(marker.style, { left: box.left + 4 + 'px', top: box.top + 4 + 'px', width: box.width - 8 + 'px', height: box.height - 8 + 'px' });
  marker.firstChild.textContent = label;
  marker.classList.toggle('lbl', !!label);
}

/**
 * Carries <o.el> by the pointer (a pointerdown event <e>). o: { els() -> elements of the grid, area() -> the cells now, phone, el, hold,
 *   special(p) -> a target outside the grid (the taskbar, a folder) or null, onMove(p), onDrop(list, moved) after a drop on cells, onSpecial(p, special) after a drop on such a target, onEnd() }.
 * The item follows the pointer (the translate property; it does not take the pointer's hit test while it is carried), the box shows its cell, the others slide away live; Escape or a lost pointer puts everything back.
 */
export function moveOnGrid(e, o) {
  const els = o.els();
  const el = o.el;
  const area0 = o.area();
  const start = arrange(els, area0, o.phone);
  const me = start.find((i) => i.el === el);
  if (!me) return;
  const r0 = el.getBoundingClientRect();
  const grab = { x: e.clientX - r0.left, y: e.clientY - r0.top };
  let t = { x: 0, y: 0 }, result = start, special = null, last = null;
  const follow = (p) => {
    const r = el.getBoundingClientRect();
    const base = { x: r.left - t.x, y: r.top - t.y };
    t = { x: p.x - grab.x - base.x, y: p.y - grab.y - base.y };
    el.style.translate = `${t.x}px ${t.y}px`;
  };
  const settleBack = (list, animate) => { const a = o.area(); show(els, list, a, { animate, skip: el }); };
  // where the item would land for this pointer: the cell box, the others slid away; a special target (the taskbar, a folder) leaves the grid as it was
  const update = (p) => {
    special = o.special?.(p) ?? null;
    const a = o.area();
    if (special) { if (result !== start) { result = start; settleBack(start, true); } showBox(null); return; }
    const to = a.at(p, grab, me);
    const moved = clamp({ ...me, ...to }, a.cols, a.rows);
    const next = place(start, moved, a.cols, a.rows, a.pages);
    if (!next) { showBox(null); return; }
    const at = next.find((i) => i.id === me.id);
    showBox(a.rect(at.page, at.col, at.row, at.w, at.h));
    if (next.some((i, n) => !result[n] || i.id !== result[n].id || i.col !== result[n].col || i.row !== result[n].row || i.page !== result[n].page)) { result = next; settleBack(next, true); }
  };
  dragGesture(e, {
    hold: o.hold,
    onTap: o.onTap,
    onStart: (p) => { el.classList.add('dragging'); o.onStart?.(p); },
    onMove: (p) => { last = p; follow(p); o.onMove?.(p); update(p); follow(p); },
    onEnd: (p, cancelled) => {
      if (!cancelled && p) update(p);          // a quick flick may end before the last frame was painted
      showBox(null);
      const before = new Map(els.map((x) => [x, x.getBoundingClientRect()]));
      el.style.translate = '';
      el.classList.remove('dragging');
      const a = o.area();
      if (cancelled) { show(els, start, a, { animate: true, before }); o.onEnd?.(); return; }
      if (special) { show(els, start, a, { animate: true, before }); o.onSpecial?.(p ?? last, special); o.onEnd?.(); return; }
      show(els, result, a, { animate: true, before });
      keep(result);
      o.onDrop?.(result, result.find((i) => i.id === me.id));
      o.onEnd?.();
    },
  });
}
