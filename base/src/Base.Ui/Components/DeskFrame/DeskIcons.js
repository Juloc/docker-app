// The icons on the wall of the desktop (decision 506) get ONE shared menu (decision 554): the page carries a single <b-context class="d-icon-menu"> (Open, Pin or Unpin, Into a folder, New folder, Remove from desk) and this script opens it for the
// icon under the pointer: a right click, Shift+F10 or the menu key on a focused icon, a long press (touch). Before it opens, the id of the icon goes into the hidden fields of the menu's forms; every line is a post to the desk page like the
// menus of the grids (ChangeDesk), so the server decides what is kept. The script also makes a folder when an icon is dragged onto another icon or onto a folder, and "New folder" picks the icon up for the next click.
// An icon can also be dragged to any free cell of the wall's grid (decision 737, cells of 96 px from the top left of the icons; a drop on another icon is still a folder) and moved a cell with Alt+Shift+an arrow; the cells are kept per device
// (ChangeDesk kind icons) and written as classes (ic-c and ic-r), so the page shows them without script too. No markup is made from text (SEC-05): the names come from the page and are set with textContent only. Without this script the icons stay plain links and the menu stays hidden.
import { openMenuAt } from './menu-at.js';

const LONG_PRESS = 500;
const SLOP = 8;
const TILE = '.d-icons .tl';
const CELL = 96;                // px from one cell to the next (an icon is 92 px and the gap 4)
const COLS = 32, ROWS = 24;     // the grid the server accepts (DeskRules.IconCols, IconRows)

// <b-icons></b-icons> stands after the wall's icons and their menu; it carries the script (no shadow DOM) and is the only mark of it in the page
function start() {
const icons = document.querySelector('.d-icons');
const box = document.querySelector('.d-icon-menu');
const desk = icons?.closest('b-desk');

if (icons && box && desk) {
  const details = () => box.querySelector(':scope > b-menu > details');
  const live = (() => { const n = document.createElement('div'); n.className = 'sr-only'; n.setAttribute('role', 'status'); n.setAttribute('aria-live', 'polite'); desk.append(n); return n; })();
  const fold = (s) => s.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase().trim();
  const nameOf = (tile) => tile.querySelector('span:last-child')?.textContent?.trim() || tile.dataset.app || '';
  const panelOf = (button) => document.getElementById(button.getAttribute('popovertarget') ?? '');
  const membersOf = (button) => [...(panelOf(button)?.querySelectorAll('a.tl[data-app]') ?? [])].map((t) => t.dataset.app);
  const folderName = (button) => panelOf(button)?.querySelector('.ft')?.textContent ?? nameOf(button);

  let current = null;       // the icon the menu is open for
  let pick = null;          // an icon picked up by "New folder": the next click on another icon makes the folder
  let dragged = null;       // the icon under a drag
  let press = null;         // a long press of a finger: { x, y, timer }
  let swallow = false;      // the release after a long press must not open the icon under the finger

  const close = () => { const d = details(); if (d) d.open = false; };
  const pinned = (id) => !!document.querySelector(`.d-dock a.d-dk[data-app="${CSS.escape(id)}"]:not([data-extra])`);

  // the menu for one icon: what does not apply is hidden, the id goes into the forms
  const fill = (tile) => {
    current = tile;
    const folder = tile.matches('button.folder');
    const id = tile.dataset.app ?? '';
    const parts = [...box.querySelectorAll('.menu > *')];
    for (const part of parts) {
      const open = part.matches('a[href="#open"]');
      part.hidden = folder ? !open : false;
      if (folder || !part.matches('form')) continue;
      const kind = part.elements.kind?.value;
      if (kind === 'pin') {
        part.hidden = pinned(id) === (part.elements.on.value === '1');
        part.elements.value.value = id;
      } else if (kind === 'home') part.elements.value.value = id;
      else if (kind === 'folder') [...part.querySelectorAll('input[name="apps"]')].at(-1).value = id;
    }
    // a heading with no line under it, and lines between nothing, are hidden too
    for (const part of parts) {
      if (!part.matches('.menu-sep, .menu-label') || part.hidden) continue;
      const next = parts.slice(parts.indexOf(part) + 1).find((p) => !p.hidden);
      const before = parts.slice(0, parts.indexOf(part)).reverse().find((p) => !p.hidden);
      if (!next || !before || (part.matches('.menu-sep') && next.matches('.menu-sep'))) part.hidden = true;
    }
  };

  const openFor = (tile, x, y) => {
    if (!tile) return;
    icons.querySelector('.sel')?.classList.remove('sel');
    tile.classList.add('sel');
    fill(tile);
    openMenuAt(details(), x, y);
  };

  // ---- the cells of the wall ----

  // the grid as it is on this screen: where cell 0,0 is and how many cells fit (the widgets keep their own room on the right)
  const grid = () => {
    const r = icons.getBoundingClientRect();
    const right = desk.querySelector('.d-widgets')?.getBoundingClientRect().left ?? desk.getBoundingClientRect().right;
    return { x: r.left, y: r.top, cols: Math.max(1, Math.min(COLS, Math.floor((right - r.left + 4) / CELL))), rows: Math.max(1, Math.min(ROWS, Math.floor((r.height + 4) / CELL))) };
  };
  const cellOfTile = (tile) => { const g = grid(), r = tile.getBoundingClientRect(); return { col: Math.round((r.left - g.x) / CELL), row: Math.round((r.top - g.y) / CELL) }; };
  const occupied = (col, row, except) => [...icons.querySelectorAll(TILE)].some((t) => { if (t === except) return false; const c = cellOfTile(t); return c.col === col && c.row === row; });
  const cellAt = (x, y) => {
    const g = grid(), col = Math.floor((x - g.x) / CELL), row = Math.floor((y - g.y) / CELL);
    return col >= 0 && row >= 0 && col < g.cols && row < g.rows ? { col, row } : null;
  };
  const isPlaced = (t) => [...t.classList].some((c) => /^ic-c\d+$/.test(c));

  // an icon in a cell: its classes change at once, the cells of every placed icon are kept (a failed save shows the page as the server has it)
  const put = async (tile, col, row) => {
    for (const c of [...tile.classList]) if (/^ic-[cr]\d+$/.test(c)) tile.classList.remove(c);
    tile.classList.add(`ic-c${col}`, `ic-r${row}`);
    const url = desk.dataset.save;
    if (!url) return;
    const list = [...icons.querySelectorAll('a.tl[data-app]')].filter(isPlaced).map((t) => { const c = cellOfTile(t); return { app: t.dataset.app, col: c.col, row: c.row }; });
    try {
      const r = await fetch(url, { method: 'POST', credentials: 'same-origin', headers: { 'Content-Type': 'application/json', 'X-Base': '1' }, body: JSON.stringify({ kind: 'icons', icons: list }) });
      if (!r.ok) location.reload();
    } catch { location.reload(); }
  };

  let marker = null;      // the cell a dragged icon would drop into
  const showCell = (cell) => {
    if (!cell) { marker?.remove(); marker = null; return; }
    if (!marker) { marker = document.createElement('div'); marker.className = 'd-cell'; desk.append(marker); }
    const g = grid(), d = desk.getBoundingClientRect();
    marker.style.left = (g.x - d.left + cell.col * CELL) + 'px';
    marker.style.top = (g.y - d.top + cell.row * CELL) + 'px';
    marker.style.width = marker.style.height = '92px';
  };
  // the cell under a drag: empty, on the wall (not over a window, the dock, the widgets or a panel)
  const freeCell = (e) => {
    if (!dragged || e.target.closest?.(`${TILE}, .d-win, .d-dock, .d-widgets, .d-bar, [popover]`)) return null;
    const cell = cellAt(e.clientX, e.clientY);
    return cell && !occupied(cell.col, cell.row, dragged) ? cell : null;
  };
  // a dragged icon is always taken by the wall: a drop that nobody handles would make the browser open the icon's link (it navigates to a dragged link)
  desk.addEventListener('dragover', (e) => {
    if (!dragged || e.target.closest?.(TILE)) return;
    const cell = freeCell(e);
    showCell(cell);
    e.preventDefault();
    if (e.dataTransfer) e.dataTransfer.dropEffect = cell ? 'move' : 'none';
  });
  desk.addEventListener('drop', (e) => {
    if (!dragged || e.target.closest?.(TILE)) return;
    e.preventDefault();
    const cell = freeCell(e);
    showCell(null);
    if (!cell) return;
    const tile = dragged;
    dragged = null;
    put(tile, cell.col, cell.row);
  });

  // ---- the ways to open it ----

  icons.addEventListener('contextmenu', (e) => {
    const tile = e.target.closest(TILE);
    if (!tile) return;
    e.preventDefault();
    e.stopPropagation();
    if (e.clientX === 0 && e.clientY === 0) { const r = tile.getBoundingClientRect(); openFor(tile, r.left, r.bottom); } else openFor(tile, e.clientX, e.clientY);
  });

  icons.addEventListener('keydown', (e) => {
    const tile = e.target.closest(TILE);
    if (e.key === 'Escape' && pick) { pick = null; icons.querySelector('.pick')?.classList.remove('pick'); return; }
    if (tile?.dataset.app && e.altKey && e.shiftKey && !e.ctrlKey && !e.metaKey && e.key.startsWith('Arrow')) {
      const at = cellOfTile(tile);
      const to = { col: at.col + (e.key === 'ArrowRight' ? 1 : e.key === 'ArrowLeft' ? -1 : 0), row: at.row + (e.key === 'ArrowDown' ? 1 : e.key === 'ArrowUp' ? -1 : 0) };
      e.preventDefault();
      e.stopPropagation();
      if (to.col >= 0 && to.row >= 0 && to.col < grid().cols && to.row < grid().rows && !occupied(to.col, to.row, tile)) put(tile, to.col, to.row);
      return;
    }
    if (!tile || !(e.key === 'ContextMenu' || (e.shiftKey && e.key === 'F10'))) return;
    e.preventDefault();
    e.stopPropagation();
    const r = tile.getBoundingClientRect();
    openFor(tile, r.left, r.bottom);
  });

  const cancelPress = () => { if (press) clearTimeout(press.timer); press = null; };
  icons.addEventListener('pointerdown', (e) => {
    if (e.pointerType === 'mouse') return;
    const tile = e.target.closest(TILE);
    if (!tile) return;
    e.stopPropagation();       // the wall's own context menu would start a press of its own
    press = { x: e.clientX, y: e.clientY, timer: setTimeout(() => {
      swallow = true;
      setTimeout(() => { swallow = false; }, 800);
      const at = press;
      press = null;
      if (at) openFor(tile, at.x, at.y);
    }, LONG_PRESS) };
  });
  icons.addEventListener('pointermove', (e) => { if (press && Math.hypot(e.clientX - press.x, e.clientY - press.y) > SLOP) cancelPress(); });
  icons.addEventListener('pointerup', cancelPress);
  icons.addEventListener('pointercancel', cancelPress);

  // ---- the lines that are not forms ----

  box.addEventListener('click', (e) => {
    const open = e.target.closest('a[href="#open"]');
    const make = e.target.closest('a[href="#folder"]');
    if (!open && !make) return;
    e.preventDefault();
    const tile = current;
    close();
    if (!tile) return;
    if (open) { tile.click(); return; }       // the click of the icon itself: a window, or the folder's panel (Desk.js)
    pick = tile.dataset.app ?? null;
    if (pick) {
      tile.classList.add('pick');
      live.textContent = (desk.dataset.wallPick ?? '').replace('{name}', nameOf(tile));
    }
  });

  // ---- a folder from two icons ----

  const send = async (step) => {
    const url = desk.dataset.save;
    if (!url) return;
    try {
      const r = await fetch(url, { method: 'POST', credentials: 'same-origin', headers: { 'Content-Type': 'application/json', 'X-Base': '1' }, body: JSON.stringify(step) });
      if (r.ok) location.reload();       // the page is written again with the folder; the windows are kept by the desk's own pagehide
    } catch { /* nothing changed; the icons stay where they are */ }
  };

  const newName = () => {
    const base = desk.dataset.folderName || 'Folder';
    const taken = new Set([...icons.querySelectorAll('button.folder')].map((b) => fold(folderName(b))));
    let name = base;
    for (let n = 2; taken.has(fold(name)); n++) name = `${base} ${n}`;
    return name;
  };

  // an icon dropped on another icon: a folder of both; on a folder: it joins
  const combine = (id, target) => {
    if (!id || !target || target.dataset.app === id) return;
    if (target.matches('button.folder')) {
      const name = folderName(target);
      send({ kind: 'folder', name, was: name, apps: [...membersOf(target).filter((a) => a !== id), id] });
    } else if (target.dataset.app) send({ kind: 'folder', name: newName(), apps: [target.dataset.app, id] });
  };

  icons.addEventListener('click', (e) => {
    if (swallow) { swallow = false; e.preventDefault(); e.stopPropagation(); return; }
    if (!pick) return;
    const tile = e.target.closest(TILE);
    const id = pick;
    pick = null;
    icons.querySelector('.pick')?.classList.remove('pick');
    if (!tile || tile.dataset.app === id) return;
    e.preventDefault();
    e.stopPropagation();       // the click that drops is not the click that selects or opens
    combine(id, tile);
  }, true);

  const over = (e) => {
    if (!dragged) return null;
    const tile = e.target.closest?.(TILE);
    return tile && tile !== dragged ? tile : null;
  };
  icons.addEventListener('dragstart', (e) => {
    const tile = e.target.closest?.('a.tl[data-app]');
    if (!tile) return;
    dragged = tile;
    cancelPress();
    e.dataTransfer?.setData('text/plain', tile.dataset.app);
    if (e.dataTransfer) e.dataTransfer.effectAllowed = 'move';
  });
  icons.addEventListener('dragover', (e) => {
    const tile = over(e);
    icons.querySelector('.drop-on')?.classList.remove('drop-on');
    if (!tile) return;
    e.preventDefault();
    tile.classList.add('drop-on');
  });
  icons.addEventListener('drop', (e) => {
    const tile = over(e);
    if (!tile) return;
    e.preventDefault();
    const id = dragged.dataset.app;
    icons.querySelector('.drop-on')?.classList.remove('drop-on');
    dragged = null;
    combine(id, tile);
  });
  icons.addEventListener('dragend', () => { dragged = null; showCell(null); icons.querySelector('.drop-on')?.classList.remove('drop-on'); });
}
}

customElements.define('b-icons', class extends HTMLElement {
  #done = false;
  connectedCallback() { if (!this.#done) { this.#done = true; start(); } }
});
