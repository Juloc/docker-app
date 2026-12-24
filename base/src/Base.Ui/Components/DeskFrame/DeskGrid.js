// The ONE grid of the desk's free items (decision 900, the owner, 22 Dec): on the wall of the desktop AND on the pages of a phone's home, app icons, folders and widgets lie in one grid of cells, each anywhere, each W x H cells (a widget from 1x1 up to the
// whole area). Pure: items in, items out, no DOM, no clock; both surfaces use it (DeskIcons.js and Widgets.js for the wall, Home.js for the phone) and the tests of the server mirror its rules (DeskRules.IconsFit).
//   An item is { id, page, col, row, w, h, kind }: id its key, kind 'app' | 'folder' | 'widget', page from 0 (a phone; the wall has one page), col and row from 0 at the top left of the page; col or row null: no cell yet.
//   place(items, moved, cols, rows, pages) puts <moved> at its cells; every item it overlaps goes to the nearest free cells of its own size, searched outward from where it was, on the same page, then on the next pages (a phone). Null when
//   something has no room (the drop is refused). settle(items, cols, rows, pages, phone) gives every item without a cell (or one that does not fit) the default arrangement: the wall puts the icons in one centred row at the top and the widgets
//   at the top right; the phone puts the widgets first, then the icons in reading order, filling the pages.
export const MAX_PAGES = 20;

const cell = (v) => Number.isInteger(v) && v >= 0;
const has = (it) => cell(it.col) && cell(it.row);
const size = (it) => ({ w: Math.max(1, it.w | 0), h: Math.max(1, it.h | 0) });

/** Two items share a cell: the same page and the boxes cross. */
export const overlaps = (a, b) => (a.page ?? 0) === (b.page ?? 0) && a.col < b.col + b.w && b.col < a.col + a.w && a.row < b.row + b.h && b.row < a.row + a.h;

/** The item with its size inside the grid and its place inside it (a size never above the grid; a cell moved back in when the box would stick out). */
export function clamp(it, cols, rows) {
  const { w, h } = size(it);
  const cw = Math.min(w, cols), ch = Math.min(h, rows);
  return { ...it, w: cw, h: ch, page: Math.max(0, it.page ?? 0), col: Math.min(Math.max(0, it.col ?? 0), cols - cw), row: Math.min(Math.max(0, it.row ?? 0), rows - ch) };
}

/** Whether the box <it> lies free among <fixed> (its own id is not counted). */
const free = (it, fixed) => !fixed.some((o) => o.id !== it.id && overlaps(it, o));

/** The cells of a page by distance from (col,row): the nearest first, then the upper, then the left. */
function* around(col, row, w, h, cols, rows) {
  const list = [];
  for (let r = 0; r + h <= rows; r++) for (let c = 0; c + w <= cols; c++) list.push({ c, r, d: (c - col) ** 2 + (r - row) ** 2 });
  list.sort((a, b) => a.d - b.d || a.r - b.r || a.c - b.c);
  yield* list;
}

/** The nearest free place of the box's size, searched outward from (col,row) on <page>, then on the next pages (at most <pages>); null when there is none. */
export function nearest(it, col, row, page, fixed, cols, rows, pages) {
  const { w, h } = size(it);
  for (let p = page; p < pages; p++) {
    for (const s of around(col, row, Math.min(w, cols), Math.min(h, rows), cols, rows)) {
      const at = { ...it, w: Math.min(w, cols), h: Math.min(h, rows), page: p, col: s.c, row: s.r };
      if (free(at, fixed)) return at;
    }
  }
  return null;
}

/**
 * <moved> goes to its cells; whoever it overlaps is pushed to the nearest free cells of its size (the bigger first, so a widget keeps its room before the icons around it), on the same page, then the next pages. The others stay where they are.
 * Returns the new list of items (the same order, new objects) or null when an item has no room anywhere.
 */
export function place(items, moved, cols, rows, pages = 1) {
  const at = clamp(moved, cols, rows);
  if (at.page >= pages) return null;
  const rest = items.filter((i) => i.id !== at.id);
  const hit = rest.filter((o) => has(o) && overlaps(at, o));
  const fixed = [at, ...rest.filter((o) => !hit.includes(o))];
  const out = new Map([[at.id, at]]);
  hit.sort((a, b) => b.w * b.h - a.w * a.h || a.row - b.row || a.col - b.col);
  for (const o of hit) {
    const to = nearest(o, o.col, o.row, o.page ?? 0, fixed, cols, rows, pages);
    if (!to) return null;
    fixed.push(to);
    out.set(o.id, to);
  }
  return items.map((i) => out.get(i.id) ?? i).concat(items.some((i) => i.id === at.id) ? [] : [at]);
}

/** The first free place in reading order (page, row, column) from the first page on; null when there is none. */
function firstFree(it, fixed, cols, rows, pages) {
  const { w, h } = size(it);
  const cw = Math.min(w, cols), ch = Math.min(h, rows);
  for (let p = 0; p < pages; p++) for (let r = 0; r + ch <= rows; r++) for (let c = 0; c + cw <= cols; c++) {
    const at = { ...it, w: cw, h: ch, page: p, col: c, row: r };
    if (free(at, fixed)) return at;
  }
  return null;
}

/**
 * Every item has a cell: the ones that have one and fit keep it (the first of two that overlap wins, the order of the list); the others take the default arrangement.
 *   the wall (phone false): the widgets at the top right (nearest free to the corner), the icons and folders in one row along the top, centred between the left edge and the widgets, a second row when more than fit;
 *   the phone (phone true): the widgets first, then the icons and folders, each in the first free place in reading order, page after page.
 * Returns the items in their order with cells; an item with no room anywhere is left out of the result's list (it is never lost from the person's data, only not shown).
 */
export function settle(items, cols, rows, pages = 1, phone = false) {
  const fixed = [];
  const out = new Map();
  const later = [];
  for (const it of items) {
    const c = clamp(it, cols, rows);
    if (has(it) && (c.page ?? 0) < pages && c.col === it.col && c.row === it.row && c.w === it.w && c.h === it.h && free(c, fixed)) { fixed.push(c); out.set(it.id, c); } else later.push(it);
  }
  const widgets = later.filter((i) => i.kind === 'widget'), rest = later.filter((i) => i.kind !== 'widget');
  const put = (it, to) => { if (to) { fixed.push(to); out.set(it.id, to); } };
  if (phone) {
    for (const it of [...widgets, ...rest]) put(it, firstFree(it, fixed, cols, rows, pages));
  } else {
    for (const it of widgets) { const { w } = size(it); put(it, nearest(it, cols - Math.min(w, cols), 0, 0, fixed, cols, rows, pages)); }
    const reserved = Math.max(0, ...[...out.values()].filter((o) => o.kind === 'widget' && o.row < 2).map((o) => cols - o.col));
    const per = Math.max(1, cols - reserved);
    rest.forEach((it, n) => {
      const inRow = Math.min(per, rest.length - Math.floor(n / per) * per);
      const col = Math.floor((per - inRow) / 2) + (n % per);
      put(it, nearest(it, col, Math.floor(n / per), 0, fixed, cols, rows, pages));
    });
  }
  return items.filter((i) => out.has(i.id)).map((i) => out.get(i.id));
}

/** What the frame of a widget of these cells asks for: the word every app understands, then the cells (WidgetSize.Query on the server, decision 968). */
export const sizeQuery = (w, h) => `?size=${w * h <= 4 ? '1x1' : h <= 2 ? '2x1' : '2x2'}&cells=${w}x${h}`;
