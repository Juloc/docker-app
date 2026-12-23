// The icons on the wall of the desktop (decision 506) get ONE shared menu (decision 554): the page carries a single <b-context class="d-icon-menu"> (Open, Pin or Unpin, Into a folder, New folder, Remove from desk) and this script opens it for the
// icon under the pointer: a right click, Shift+F10 or the menu key on a focused icon, a long press (touch). Before it opens, the id of the icon goes into the hidden fields of the menu's forms; every line is a post to the desk page like the
// menus of the grids (ChangeDesk), so the server decides what is kept. The script also makes a folder when an icon is dragged onto another icon or onto a folder, and "New folder" picks the icon up for the next click.
// (decision 900: the wall is ONE grid of cells for icons, folders and widgets, GridMove.js and DeskGrid.js; a drop on another icon pushes it aside, a drop on a folder joins it.) An icon can also be dragged (the shared drag helper Drag.js: a mouse after a few pixels, a finger after a long press; a finger that lets go without moving gets the menu) to any free cell of the wall's grid (decision 737, cells of 96 px from the top left of the icons; a drop on another icon is still a folder), into the taskbar (a pin, decision 822), and moved a cell with Alt+Shift+an arrow; "Sort icons" in the wall's menu puts them in order by name; the cells are kept per device
// (ChangeDesk kind icons) and written as classes (ic-c and ic-r), so the page shows them without script too. No markup is made from text (SEC-05): the names come from the page and are set with textContent only. Without this script the icons stay plain links and the menu stays hidden.
import { openMenuAt } from './menu-at.js';
import { place, clamp } from './DeskGrid.js';
import { wallArea, gridEls, arrange, show, keep, saveGrid, moveOnGrid } from './GridMove.js';

const TILE = '.d-icons .tl';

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

  // ---- the cells of the wall (decision 900): ONE grid of 96 px cells for icons, folders and widgets (GridMove.js, DeskGrid.js) ----

  const area = () => wallArea(icons);
  const els = () => gridEls(icons);
  // every item stands in its cell: the person's where they fit, the default arrangement for the rest (the icons in a row along the top, centred; the widgets at the top right)
  const lay = (animate = false) => { if (icons.clientWidth) show(els(), arrange(els(), area(), false), area(), { animate }); };      // not while the wall is hidden (a phone)
  const save = (list) => saveGrid(desk.dataset.save, list);
  let resize = 0;
  new ResizeObserver(() => { cancelAnimationFrame(resize); resize = requestAnimationFrame(() => lay()); }).observe(icons);
  lay();
  const settled = () => arrange(els(), area(), false);

  // ---- dragging an icon (decision 822): onto a free cell the others make room, onto a folder (it joins), into the taskbar (a pin) ----

  let hover = null;
  const dock = () => desk.querySelector('.d-dock');
  const clearHover = () => { hover?.classList.remove('drop-on'); hover = null; dock()?.classList.remove('drop-pin'); };

  // what is under the pointer outside the grid: the taskbar (a pin), a folder (the icon joins)
  const specialAt = (p, tile) => {
    const el = document.elementFromPoint(p.x, p.y);
    if (!el) return null;
    if (el.closest('.d-dock')) return { kind: 'dock' };
    const other = el.closest('button.folder');
    return other && icons.contains(other) && other !== tile ? { kind: 'folder', tile: other } : null;
  };

  // an icon dropped on the taskbar is pinned where it was let go (Desk.js pinAt)
  const pin = (tile, x) => { desk.pinAt?.(tile.dataset.app, x, tile); };

  icons.addEventListener('pointerdown', (e) => {
    if (e.pointerType === 'mouse' && e.button !== 0) return;
    const tile = e.target.closest(TILE);
    if (!tile) return;
    if (e.pointerType === 'touch') e.stopPropagation(); else e.preventDefault();      // a finger: the wall's own context menu would start a press of its own; a mouse: no text selection, no ghost picture of the link
    moveOnGrid(e, {
      els, area, el: tile, phone: false,
      special: (p) => { clearHover(); const t = specialAt(p, tile); if (t?.kind === 'folder') { hover = t.tile; hover.classList.add('drop-on'); } else if (t?.kind === 'dock' && !pinned(tile.dataset.app)) dock()?.classList.add('drop-pin'); return t; },
      onDrop: (list) => save(list),
      onSpecial: (p, t) => { if (!tile.dataset.app) return; if (t.kind === 'folder') combine(tile.dataset.app, t.tile); else if (t.kind === 'dock') pin(tile, p.x); },      // a folder is moved like an icon, it joins and pins nothing
      onEnd: clearHover,
      onTap: (p) => openFor(tile, p.x, p.y),      // a finger held and let go without moving: the icon's menu, as a long press does everywhere
    });
  });

  // "Sort icons" in the wall's menu: the apps stand in order by name, top to bottom and then the next column, around the folders and widgets; the layout is kept
  desk.addEventListener('click', (e) => {
    const sort = e.target.closest?.('b-context[data-context="desk"] .menu a[href="#sort"]');
    if (!sort) return;
    e.preventDefault();
    sort.closest('details')?.removeAttribute('open');
    const g = area();
    const list = settled();
    const others = list.filter((i) => i.kind !== 'app');
    const apps = list.filter((i) => i.kind === 'app').sort((a, b) => nameOf(a.el).localeCompare(nameOf(b.el), document.documentElement.lang || undefined, { sensitivity: 'base' }));
    const taken = (c, r) => others.some((o) => c >= o.col && c < o.col + o.w && r >= o.row && r < o.row + o.h);
    const sorted = [];
    let n = 0;
    for (let c = 0; c < g.cols && n < apps.length; c++) for (let r = 0; r < g.rows && n < apps.length; r++) if (!taken(c, r)) sorted.push({ ...apps[n++], page: 0, col: c, row: r, w: 1, h: 1 });
    const all = [...others, ...sorted];
    show(els(), all, g, { animate: true });
    keep(all);
    save(all);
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
      const list = settled(), g = area();
      const me = list.find((i) => i.el === tile);
      e.preventDefault();
      e.stopPropagation();
      if (!me) return;
      const to = clamp({ ...me, col: me.col + (e.key === 'ArrowRight' ? 1 : e.key === 'ArrowLeft' ? -1 : 0), row: me.row + (e.key === 'ArrowDown' ? 1 : e.key === 'ArrowUp' ? -1 : 0) }, g.cols, g.rows);
      const next = place(list, to, g.cols, g.rows, g.pages);
      if (!next || (to.col === me.col && to.row === me.row)) return;
      show(els(), next, g, { animate: true });
      keep(next);
      save(next);
      return;
    }
    if (!tile || !(e.key === 'ContextMenu' || (e.shiftKey && e.key === 'F10'))) return;
    e.preventDefault();
    e.stopPropagation();
    const r = tile.getBoundingClientRect();
    openFor(tile, r.left, r.bottom);
  });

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

}
}

customElements.define('b-icons', class extends HTMLElement {
  #done = false;
  connectedCallback() { if (!this.#done) { this.#done = true; start(); } }
});
