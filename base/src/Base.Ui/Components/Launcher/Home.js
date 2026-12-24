// <b-home class="launcher" data-save="/api/desk">: the home screen of a phone arranged like the Pixel launcher (decision 469, SHELL-03). The server writes the whole launcher and it works without this
// (PAGE-01: the apps open, the app menu "⋯" and the forms of the folders change the desk); this adds what a hand does:
//   - hold an icon of the home screen or the dock, or an empty place: the home screen is edited (decision 851): the icons shrink a little, each has a "-" that takes it off the home screen, a finger drags an icon at once,
//     a tap on an icon opens its menu, "Widgets" opens the picker and "Done", Escape or Back end it; hold an icon of the drawer and the icon is carried onto the home screen;
//   - a mouse drags an icon after a few pixels, without a hold (and a hold of a mouse opens the menu, as before);
//   - drop on a folder: it joins; on the dock: it is pinned (a full dock swaps with the icon under the finger); the "Remove" target at the top takes the
//     icon from the home screen only (it is never uninstalled); an icon of the dock dragged up onto the home screen leaves the dock;
//   - the home screen is ONE free grid (decision 900, the owner, 22 Dec): apps, folders and widgets each lie at cells of a page of 4 columns (as many rows as fit, at least four), anywhere; the pages scroll sideways with snap, dots under them.
//     An item is carried by GridMove.js (a white-glass box shows its cells, the others slide away live with the result of DeskGrid.js place(), the drop keeps every item's cells, kind "icons"); an item held for 450 ms against the left or right edge
//     turns the page (at the last page a new empty one opens). A drop on a folder joins it, on the dock pins it, on the "Remove" target takes it off; an icon carried in from the drawer, the dock or a folder lands on the cell under the finger;
//   - a swipe up on the home screen opens the drawer, a swipe down at the top of the drawer closes it (not from the strip at the bottom edge, which Switch.js uses for the open apps).
// What it sends to POST /api/desk (this origin, header X-Base): kind "home" (an app, where it goes, the place, and the favourites and dock as they were shown, so the first arrangement of a desk makes the shown apps the
// favourites) and kind "folder" (a folder's name and its apps). Each change is sent as it is made, one after the other. No markup is made from text: nodes are made with createElement and textContent (dom.js, SEC-05).
import { h, word, fragment, styled } from './dom.js';
import { openMenuAt } from './menu-at.js';
import { arrange, show, keep, saveGrid, moveOnGrid, showBox, phoneEls, payload } from './GridMove.js';
import { place, clamp } from './DeskGrid.js';

const SLOP = 6;            // px a mouse must move before a press is a drag, and a held finger before it drags
const HOLD = 360;          // ms a finger holds before the icon lifts
const SWIPE = 72;          // px of a swipe up that opens the drawer
const TILE = 'a.tl[data-app]';
const COLS = 4;            // columns of a page
const MIN_ROWS = 4;        // rows of a page at least
const MAX_PAGES = 20;      // the server's limit (DeskRules.MaxPages)
const ROW = 92;            // px of a row of a page (a tile and its gap): how many fit decides the rows of a page
const EDGE = 24;           // px from the pager's edge where a dragged icon turns the page
const DWELL = 450;         // ms an icon waits at the edge before the page turns
const fold = (s) => s.trim().toLowerCase();

class BHome extends HTMLElement {
  #press = null;            // a pointer is down on an icon: { tile, zone, sx, sy, x, y, touch, timer, held }
  #drag = null;             // an icon is lifted: { tile, zone, ghost, over, menu }
  #pick = null;             // an icon picked up by the keyboard
  #swallow = false;
  #swipe = null;            // a finger on the home screen: { x, y, top, scroll }
  #queue = Promise.resolve();
  #live = null;
  #picked = null;           // the layout while an icon is picked up by the keyboard
  #over = null;             // the special target a carried item is over
  #rows = 0;                // the rows of a page on this screen
  #tileH = 0;               // px of a tile as its content has it
  #count = 0;               // the pages the pager has now
  #edgeDir = 0; #edgeTimer = 0;   // an item held at the pager's edge turns the page
  #extra = false;           // while an icon is dragged: one empty page at the end
  #page = 0;                // the page that shows
  #w = 0;                   // the pager's width when it was laid out
  #seen = new WeakSet();    // the pagers whose scroll is watched
  #watch = null;

  connectedCallback() {
    this.addEventListener('pointerdown', this.#down);
    this.addEventListener('click', this.#click, true);
    this.addEventListener('contextmenu', this.#menu, true);
    this.addEventListener('dragstart', this.#nodrag);
    this.addEventListener('keydown', this.#key);
    this.addEventListener('focusout', this.#focusout);
    addEventListener('blur', this.#lost);
    document.addEventListener('visibilitychange', this.#hidden);
    this.addEventListener('touchmove', this.#touchmove, { passive: false });
    this.addEventListener('touchstart', this.#tstart, { passive: true });
    this.addEventListener('touchend', this.#tend, { passive: true });
    this.addEventListener('touchcancel', this.#tcancel, { passive: true });
    addEventListener('resize', this.#resized);
    this.#watch = new ResizeObserver(() => { if (this.#fav && this.#fav.clientWidth !== this.#w) { this.#rows = 0; this.#layout(); } });
    if (this.#fav) this.#watch.observe(this.#fav);
    this.#layout();
  }

  disconnectedCallback() {
    this.removeEventListener('pointerdown', this.#down);
    this.removeEventListener('click', this.#click, true);
    this.removeEventListener('contextmenu', this.#menu, true);
    this.removeEventListener('dragstart', this.#nodrag);
    this.removeEventListener('keydown', this.#key);
    this.removeEventListener('focusout', this.#focusout);
    removeEventListener('blur', this.#lost);
    document.removeEventListener('visibilitychange', this.#hidden);
    this.removeEventListener('touchmove', this.#touchmove);
    this.removeEventListener('touchstart', this.#tstart);
    this.removeEventListener('touchend', this.#tend);
    this.removeEventListener('touchcancel', this.#tcancel);
    removeEventListener('resize', this.#resized);
    this.#watch?.disconnect();
    this.#end();
  }


  // ---- the pages: ONE free grid (decision 900): every app, folder and widget has a page and cells; the pager scrolls sideways with snap and the dots show the page. The rules are DeskGrid.js, the moving GridMove.js ----

  #resized = () => { if (!this.#drag && !this.editing) requestAnimationFrame(() => { this.#rows = 0; this.#layout(); }); };

  /** The items of the grid: the app units (a tile with its menu), the folders and the widget tiles. */
  #items() { return phoneEls(this.#fav); }

  /** The grid for Widgets.js and the drag: the elements, the cells now, and that it is a phone's (the default arrangement fills pages). */
  grid() { return { els: () => this.#items(), area: () => this.#area(), phone: true }; }

  /** The cells as they are on this screen: four columns a page, as many rows as fit (at least four), the page the pointer is over from the scroll. */
  #area() {
    const fav = this.#fav;
    const r = fav.getBoundingClientRect();
    const cs = getComputedStyle(fav);
    const colw = (fav.clientWidth || 1) / COLS;
    const gap = parseFloat(cs.rowGap) || 12;
    const tile = this.#tileH || ROW - gap;
    const pitch = tile + gap;
    const top = parseFloat(cs.paddingTop) || 0;
    // the rows a page has are measured once for this size of the screen, not again while the editing or the dots change the room (an item must not move to another page because a bar appeared)
    this.#rows ||= Math.max(MIN_ROWS, Math.floor((fav.clientHeight - top - (parseFloat(cs.paddingBottom) || 0) + gap) / pitch));
    const rows = this.#rows;
    return {
      cols: COLS, rows, pages: MAX_PAGES, stride: COLS, cw: colw, ch: pitch, tile, gap,
      // the page that shows takes the item: let go past the last column it must not land on the next page, which is not on the screen
      at: (p, grab) => ({ page: Math.max(0, Math.round(fav.scrollLeft / (fav.clientWidth || 1))), col: Math.max(0, Math.min(COLS - 1, Math.round((p.x - grab.x - r.left) / colw))), row: Math.round((p.y - grab.y - r.top - top) / pitch) }),
      rect: (page, col, row, w, h) => ({ left: r.left - fav.scrollLeft + (page * COLS + col) * colw, top: r.top + top + row * pitch, width: w * colw, height: h * pitch - gap }),
      sync: (list) => this.#pages(Math.max(1, ...list.map((i) => i.page + 1))),
    };
  }

  /** The pager has <n> pages (and at the end one empty one while an item is carried): the columns, the snap points and the dots. */
  #pages(n) {
    const fav = this.#fav;
    const count = Math.max(n, this.#extra ? n + 1 : 0);
    if (!fav || count === this.#count) return;
    this.#count = count;
    const colw = (fav.clientWidth || 1) / COLS;
    fav.style.gridTemplateColumns = `repeat(${count * COLS}, ${colw}px)`;
    for (const k of fav.querySelectorAll(':scope > .l-snap')) k.remove();
    for (let p = 0; p < count; p++) { const k = h('i', { class: 'l-snap', 'aria-hidden': 'true' }); k.style.gridColumn = `${p * COLS + 1} / span ${COLS}`; k.style.gridRow = '1 / -1'; fav.append(k); }
    for (const d of this.querySelectorAll('.l-dots')) d.remove();
    if (count > 1) {
      const dots = h('div', { class: 'l-dots', 'aria-hidden': 'true' });
      for (let i = 0; i < count; i++) dots.append(h('span'));
      fav.after(dots);
      this.#dots();
    }
  }

  /** Every item gets its cells: the person's where they fit, the default arrangement (widgets first, then the icons in reading order, filling pages) for the rest. */
  #layout() {
    const fav = this.#fav;
    if (!fav) return;
    const width = fav.clientWidth;
    if (!width) return;
    fav.classList.add('l-paged');
    if (!this.#tileH) {
      // the height of a tile as its content has it (icon, gap and two lines of the name), measured once on the plain grid
      this.#tileH = Math.ceil(Math.max(0, ...[...fav.querySelectorAll(TILE)].slice(0, 8).map((t) => this.#unit(t).getBoundingClientRect().height))) || ROW - 12;
    }
    this.#count = 0;
    const area = this.#area();
    const els = this.#items();
    const list = arrange(els, area, true);
    fav.style.gridTemplateRows = `repeat(${area.rows}, ${area.tile}px)`;
    this.#pages(Math.max(1, ...list.map((i) => i.page + 1)));
    show(els, list, area);
    this.#w = width;
    if (!this.#seen.has(fav)) {
      this.#seen.add(fav);
      fav.addEventListener('scroll', () => { const at = Math.round(fav.scrollLeft / (fav.clientWidth || 1)); if (at !== this.#page) { this.#page = at; this.#dots(); } }, { passive: true });
    }
    this.#page = Math.min(this.#page, this.#count - 1);
    fav.scrollLeft = this.#page * width;
  }

  /** The dot of the page that shows is the filled one. */
  #dots() {
    const dots = this.querySelector('.l-dots');
    if (dots) [...dots.children].forEach((d, i) => d.classList.toggle('on', i === this.#page));
  }

  #saveGrid(list) { saveGrid(this.dataset.save, list); }

  // ---- the editing of the home screen ----

  get editing() { return this.classList.contains('editing'); }

  /** Starts or ends the editing: the class shows the mode, every icon of the home screen and the dock gets its "-" (made with createElement, SEC-05). */
  edit(on) {
    if (on === this.editing) return;
    this.classList.toggle('editing', on);
    this.#decorate();
    if (!on) this.#end();
  }

  #decorate() {
    for (const b of this.querySelectorAll('.l-rm')) b.remove();
    if (!this.editing) return;
    for (const unit of [...this.#homeUnits(), ...this.#dockUnits()]) {
      const tile = this.#tileOf(unit);
      if (!tile) continue;
      const label = `${word(this, 'remove')} ${this.#name(tile)}`;
      unit.append(h('button', { class: 'l-rm', type: 'button', 'aria-label': label, title: label }));
    }
  }

  // ---- what the home screen is: read from the markup the server wrote ----

  get #fav() { return this.querySelector('.l-fav'); }
  get #dock() { return this.querySelector('.l-dock'); }
  get #drawer() { return this.querySelector('.l-drawer'); }
  get #scroller() { return this.querySelector('.l-scroll'); }

  #unit(tile) { return tile.parentElement?.classList.contains('d-tile') ? tile.parentElement : tile; }
  #tileOf(unit) { return unit.matches(TILE) ? unit : unit.querySelector(TILE); }
  #name(tile) { return tile.querySelector('span:last-child')?.textContent ?? tile.dataset.app; }

  /** The icons of the home screen and of the dock, in order, as they stand now (units: the tile with its menu). */
  #homeUnits() { return [...(this.#fav?.children ?? [])].filter((c) => !c.matches('button.folder, .l-widgets, .l-snap')); }
  #dockUnits() { return [...(this.#dock?.children ?? [])]; }
  #ids(units) { return units.map((u) => this.#tileOf(u)?.dataset.app).filter(Boolean); }
  #folderButtons() { return [...(this.#fav?.querySelectorAll(':scope > button.folder') ?? [])]; }
  #panel(button) { return this.querySelector('#' + CSS.escape(button.getAttribute('popovertarget') ?? '')); }
  #folder(button) {
    const panel = this.#panel(button);
    return { button, panel, name: panel?.querySelector('.ft')?.textContent ?? '', apps: [...(panel?.querySelectorAll(TILE) ?? [])].map((t) => t.dataset.app) };
  }

  #zone(tile) {
    if (tile.closest('.l-drawer')) return 'drawer';
    if (tile.closest('.l-dock')) return 'dock';
    if (tile.closest('.fo')) return 'panel';
    return tile.closest('.l-fav') ? 'home' : '';
  }

  // ---- hold and drag with a pointer ----

  #nodrag = (e) => { if (e.target.closest?.(TILE)) e.preventDefault(); };

  #menu = (e) => { if (this.#press || this.#drag) { e.preventDefault(); e.stopImmediatePropagation(); } };

  #touchmove = (e) => { if (this.#drag) e.preventDefault(); };

  #click = (e) => {
    if (this.#swallow) { e.preventDefault(); e.stopPropagation(); return; }
    if (e.target.closest?.('[data-act="done"]')) { e.preventDefault(); this.edit(false); return; }
    if (!this.editing) return;
    const rm = e.target.closest?.('.l-rm');
    if (rm) {
      e.preventDefault(); e.stopPropagation();
      const tile = this.#tileOf(rm.parentElement);
      if (tile) this.#drop({ tile, zone: this.#zone(tile), ids: { home: this.#ids(this.#homeUnits()), dock: this.#ids(this.#dockUnits()) } }, { kind: 'remove' });
      return;
    }
    const tile = e.target.closest?.(TILE);
    if (!tile || this.#zone(tile) === 'drawer') return;
    e.preventDefault(); e.stopPropagation();            // editing: a tap on an icon opens its menu, it does not start the app
    const details = this.#details(tile);
    if (details) { const r = tile.getBoundingClientRect(); openMenuAt(details, r.left, r.bottom + 6); }
  };

  #down = (e) => {
    this.#unpick();                                                       // a pick of the keyboard does not block the pointer
    if (this.#drag || this.#press || (e.pointerType === 'mouse' && e.button !== 0)) return;
    const tile = e.target.closest?.(TILE) ?? e.target.closest?.('.l-fav > button.folder');
    if (!tile || !this.contains(tile)) { this.#emptyDown(e); return; }
    if (this.editing && e.target.closest?.('.l-rm')) return;
    const zone = this.#zone(tile);
    if (zone === 'home') { this.#carry(e, tile); return; }
    const touch = e.pointerType !== 'mouse';
    if (!zone) return;
    const press = { id: e.pointerId, tile, zone, sx: e.clientX, sy: e.clientY, x: e.clientX, y: e.clientY, touch, timer: 0, held: false };
    this.#press = press;
    if (touch && !(this.editing && zone !== 'drawer')) press.timer = setTimeout(() => this.#hold(press), HOLD);
    addEventListener('pointermove', this.#move);
    addEventListener('pointerup', this.#up);
    addEventListener('pointercancel', this.#cancel);
    addEventListener('keydown', this.#esc, true);
  };

  #move = (e) => {
    const press = this.#press;
    if (!press || e.pointerId !== press.id) return;                       // a second finger is not this press
    press.x = e.clientX; press.y = e.clientY;
    const far = Math.hypot(e.clientX - press.sx, e.clientY - press.sy);
    if (this.#drag) { this.#follow(e.clientX, e.clientY); return; }
    if (press.held) { if (far > SLOP) this.#lift(press); return; }        // the menu is open: moving closes it and drags
    if (!press.touch && far > SLOP) this.#lift(press);
    else if (press.touch && this.editing && far > SLOP) this.#lift(press);          // editing: a finger drags an icon at once
    else if (press.touch && far > SLOP * 2) this.#end();                  // a swipe: the page scrolls, nothing lifts
  };

  #up = (e) => {
    const drag = this.#drag;
    const press = this.#press;
    if (press && e.pointerId !== press.id) return;
    if (!drag) {
      const held = press?.held;
      this.#end();
      if (held) { this.#swallow = true; setTimeout(() => { this.#swallow = false; }, 400); }   // the finger lifts from a held icon whose menu stays open: no tap
      return;
    }
    const over = this.#target(e.clientX, e.clientY, drag);
    this.#end();
    this.#drop(drag, over);
  };

  #cancel = (e) => { if (e.isTrusted && (!this.#press || e.pointerId === this.#press.id)) this.#end(); };         // my own pointercancel (sent to the context menu) is not the browser's

  #esc = (e) => { if (e.key === 'Escape' && (this.#drag || this.#press)) { e.preventDefault(); e.stopPropagation(); this.#end(); } };

  /** An item of the home grid (an app, a folder) is carried (GridMove.js): by a mouse after a few pixels, by a finger at once in the editing, else after a long press (which starts the editing); the others slide away live, the drop keeps every item's cells. */
  #carry(e, tile) {
    const unit = this.#unit(tile);
    const touch = e.pointerType !== 'mouse';
    const fav = this.#fav;
    const folder = tile.matches('button.folder');
    this.#unpick();
    moveOnGrid(e, {
      ...this.grid(), el: unit, hold: touch && !this.editing ? HOLD : 0,
      onStart: () => {
        this.#swallow = true;
        for (const d of this.querySelectorAll('b-menu > details[open]')) d.open = false;
        for (const p of this.querySelectorAll('.l-drawer:popover-open, .fo:popover-open')) { try { p.hidePopover(); } catch { /* gone */ } }
        if (!this.editing) this.edit(true);
        fav.style.scrollSnapType = 'none';          // the pager turns by script while an item is carried
        this.classList.add('dragging');
      },
      onMove: (p) => { const t = this.#special(p.x, p.y, tile); if (t !== this.#over) { this.#mark(this.#over, false); this.#mark(t, true); this.#over = t; } this.#edge(p.x); },
      special: (p) => { const t = this.#special(p.x, p.y, tile); return t && t.kind !== 'panel' ? t : null; },
      onDrop: (list) => this.#saveGrid(list),
      onSpecial: (p, t) => { if (!folder) this.#drop({ tile, zone: 'home', ids: { home: this.#ids(this.#homeUnits()), dock: this.#ids(this.#dockUnits()) } }, t); },
      onEnd: () => {
        this.#mark(this.#over, false); this.#over = null;
        this.#stopEdge();
        fav.style.scrollSnapType = '';
        this.classList.remove('dragging');
        if (this.#extra) { this.#extra = false; this.#layout(); }
        setTimeout(() => { this.#swallow = false; }, 400);
      },
    });
  }

  /** A finger that holds still on a free place of the home screen (not on a widget, a button or a link) starts the editing. */
  #emptyDown(e) {
    if (e.pointerType === 'mouse' || this.editing || this.#press || this.#drag) return;
    if (!e.target.closest?.('.l-scroll') || e.target.closest?.('.wg, button, a, .fo, [popover]')) return;
    const press = { id: e.pointerId, tile: null, zone: '', sx: e.clientX, sy: e.clientY, x: e.clientX, y: e.clientY, touch: true, timer: 0, held: false };
    this.#press = press;
    press.timer = setTimeout(() => { if (this.#press === press) { this.#end(); this.edit(true); this.#swallow = true; setTimeout(() => { this.#swallow = false; }, 400); } }, HOLD);
    addEventListener('pointermove', this.#move);
    addEventListener('pointerup', this.#up);
    addEventListener('pointercancel', this.#cancel);
    addEventListener('keydown', this.#esc, true);
  }

  /** The menu of an icon, when it has one. */
  #details(tile) { return tile.closest('b-context')?.querySelector(':scope > b-menu > details') ?? null; }

  /** A finger held an icon for a moment: from the drawer it is carried, elsewhere it lifts and its menu opens (the Pixel does both). */
  #hold(press) {
    if (this.#press !== press || this.#drag) return;
    press.held = true;
    this.#swallow = true;
    press.tile.dispatchEvent(new PointerEvent('pointercancel', { bubbles: true }));       // the context menu's own timer must not open a second menu
    if (press.zone === 'home' || press.zone === 'dock') { this.edit(true); return; }          // the finger moves on: #move lifts the icon
    const details = press.zone === 'drawer' ? null : this.#details(press.tile);
    if (!details) { this.#lift(press); return; }
    press.tile.classList.add('held');
    const r = press.tile.getBoundingClientRect();
    openMenuAt(details, r.left, r.bottom + 6);
  }

  /** The icon lifts: a ghost follows the pointer, the icon is dimmed, the menu closes, and the remove target shows. */
  #lift(press) {
    if (this.#press !== press || this.#drag) return;
    press.started = true;
    this.#swallow = true;
    clearTimeout(press.timer);
    for (const d of this.querySelectorAll('b-menu > details[open]')) d.open = false;
    // an open drawer or folder closes: the icon is carried over the home screen
    for (const p of this.querySelectorAll('.l-drawer:popover-open, .fo:popover-open')) { try { p.hidePopover(); } catch { /* gone */ } }
    const icon = press.tile.querySelector('.ico');
    const ghost = h('div', { class: 'grid-ghost', popover: 'manual' }, icon ? icon.cloneNode(true) : null);       // the themed icon (decision 468) is copied, not drawn from text
    this.append(ghost);
    ghost.showPopover();
    if (this.#fav) this.#fav.style.scrollSnapType = 'none';          // the pager turns by script while an icon is carried
    this.#drag = { tile: press.tile, zone: press.zone, ghost, over: null, dir: 0, edge: 0, ids: { home: this.#ids(this.#homeUnits()), dock: this.#ids(this.#dockUnits()) } };
    press.tile.classList.remove('held');
    press.tile.classList.add('lifted');
    this.classList.add('dragging');
    this.#follow(press.x, press.y);
  }

  #follow(x, y) {
    const drag = this.#drag;
    drag.ghost.style.transform = `translate(${Math.round(x - 26)}px, ${Math.round(y - 26)}px)`;
    const over = this.#target(x, y, drag);
    this.#mark(drag.over, false);
    this.#mark(over, true);
    drag.over = over;
    const a = over?.kind === 'cell' ? this.#area() : null;
    showBox(a ? a.rect(over.spot.page, over.spot.col, over.spot.row, 1, 1) : null);
    this.#edge(x);
  }

  /** An item that stays within 24 px of the pager's left or right edge for 450 ms turns the page that way, and again while it stays (at the last page one empty page opens). */
  #edge(x) {
    const r = this.#fav?.getBoundingClientRect();
    const dir = !r ? 0 : x <= r.left + EDGE ? -1 : x >= r.right - EDGE ? 1 : 0;
    if (dir === this.#edgeDir) return;
    clearTimeout(this.#edgeTimer);
    this.#edgeDir = dir;
    if (dir) this.#edgeTimer = setTimeout(() => this.#turn(dir), DWELL);
  }

  #turn(dir) {
    const fav = this.#fav;
    if (!fav || this.#edgeDir !== dir) return;
    const to = Math.round(fav.scrollLeft / fav.clientWidth) + dir;
    if (to < 0) return;
    if (to >= this.#count) {
      if (this.#extra) return;
      this.#extra = true;
      this.#pages(this.#count);
    }
    fav.scrollTo({ left: to * fav.clientWidth, behavior: 'smooth' });
    this.#edgeTimer = setTimeout(() => this.#turn(dir), DWELL + 300);
  }

  #stopEdge() { clearTimeout(this.#edgeTimer); this.#edgeDir = 0; }

  #mark(over, on) {
    if (!over) return;
    if (over.kind === 'remove' || over.kind === 'dock') over.el.classList.toggle('drop', on);
    else if (over.kind === 'folder') over.el.classList.toggle('drop', on);
  }

  /** What is under the finger outside the cells of the pager: the remove target, the dock, a folder (the item joins it), or none. */
  #special(x, y, tile) {
    const remove = this.querySelector('.l-remove');
    const rr = remove.getBoundingClientRect();
    if (y < rr.bottom + 12 && x >= rr.left - 40 && x <= rr.right + 40) return { kind: 'remove', el: remove };
    const dock = this.#dock;
    const dr = dock.getBoundingClientRect();
    if (y >= dr.top - 8 && y <= dr.bottom + 8) {
      const others = this.#dockUnits().filter((u) => this.#tileOf(u) !== tile);
      let at = others.filter((u) => { const r = u.getBoundingClientRect(); return x > r.left + r.width / 2; }).length;
      const under = others.findIndex((u) => { const r = u.getBoundingClientRect(); return x >= r.left && x <= r.right; });
      if (under >= 0) at = under;                                // a full dock swaps with the icon under the finger (the server knows)
      return { kind: 'dock', el: dock, at, free: others.length < 4 };
    }
    const panel = document.elementFromPoint(x, y)?.closest('.fo');
    if (panel && this.contains(panel) && !panel.closest('.l-drawer')) return { kind: 'panel', el: panel, button: this.#folderButtons().find((b) => this.#panel(b) === panel) };
    for (const button of this.#folderButtons()) {
      if (button === tile) continue;
      const r = button.getBoundingClientRect();
      if (x >= r.left + r.width * 0.2 && x <= r.right - r.width * 0.2 && y >= r.top + r.height * 0.2 && y <= r.bottom - r.height * 0.2) return { kind: 'folder', el: button, button };
    }
    return null;
  }

  /** What an item lifted from the drawer, the dock or a folder is over: a special target, or the cell of the pager under it. */
  #target(x, y, drag) {
    const special = this.#special(x, y, drag.tile);
    if (special) return special;
    const fav = this.#fav;
    const r = fav?.getBoundingClientRect();
    if (!r || x < r.left || x > r.right || y < r.top || y > r.bottom) return null;
    const a = this.#area();
    const spot = clamp({ ...a.at({ x, y }, { x: a.cw / 2, y: a.tile / 2 }), w: 1, h: 1 }, a.cols, a.rows);
    return { kind: 'cell', spot };
  }

  #end() {
    clearTimeout(this.#press?.timer);
    removeEventListener('pointermove', this.#move);
    removeEventListener('pointerup', this.#up);
    removeEventListener('pointercancel', this.#cancel);
    removeEventListener('keydown', this.#esc, true);
    const drag = this.#drag;
    const press = this.#press;
    this.#press = null;
    this.#drag = null;
    press?.tile?.classList.remove('held');
    if (drag) {
      this.#mark(drag.over, false);
      clearTimeout(drag.edge);
      if (this.#fav) this.#fav.style.scrollSnapType = '';
      showBox(null);
      this.#stopEdge();
      drag.tile.classList.remove('lifted');
      try { drag.ghost.hidePopover(); } catch { /* already gone */ }
      drag.ghost.remove();
      this.classList.remove('dragging');
      if (this.#extra) { this.#extra = false; this.#layout(); }          // the page that was opened for a drop is closed; a drop on it makes it a page for real
    }
    if (drag || press?.held) setTimeout(() => { this.#swallow = false; }, 400);       // the click that follows a drag or a hold
  }

  // ---- the swipes: up on the home screen opens the drawer, down at the top of the drawer closes it ----

  /** The box under the finger that can still scroll up (the widgets, the apps beyond five rows): a swipe up there scrolls it, it does not open the drawer. At its end it does. */
  #scrollsUp(target) {
    for (const sel of ['.l-widgets', '.l-fav']) {
      const box = target.closest?.(sel);
      if (box && box.scrollHeight > box.clientHeight + 1 && box.scrollTop + box.clientHeight < box.scrollHeight - 2) return true;
    }
    return false;
  }

  #tstart = (e) => {
    if (e.touches.length !== 1) { this.#swipe = null; return; }
    const t = e.touches[0];
    const inDrawer = !!e.target.closest?.('.l-drawer');
    this.#swipe = {
      x: t.clientX, y: t.clientY, drawer: inDrawer, scroll: this.#drawer?.scrollTop ?? 0,
      ok: !e.target.closest?.('.l-edge, .fo, .l-recents') && !this.querySelector('.l-recents:popover-open') && !this.#press && !this.#drag && (inDrawer || !this.#scrollsUp(e.target)),
    };
  };

  #tcancel = () => { this.#swipe = null; };

  #tend = (e) => {
    const s = this.#swipe;
    this.#swipe = null;
    if (!s || !s.ok || this.#drag || this.#press?.held) return;
    const t = e.changedTouches[0];
    const dx = t.clientX - s.x;
    const dy = t.clientY - s.y;
    if (Math.abs(dx) > Math.abs(dy) * 0.7) return;
    const drawer = this.#drawer;
    if (!drawer) return;
    if (s.drawer) {
      if (dy > SWIPE && s.scroll === 0 && drawer.scrollTop === 0 && drawer.matches(':popover-open')) drawer.hidePopover();
      return;
    }
    if (-dy > SWIPE && !document.querySelector(':popover-open') && !drawer.matches(':popover-open')) drawer.showPopover();
  };

  // ---- the keyboard: Space picks an icon of the home screen up, the arrow keys choose the place, Enter drops it, Escape cancels ----

  #key = (e) => {
    if (e.key === 'Escape' && this.editing && !this.#pick && !document.querySelector(':popover-open')) { e.preventDefault(); this.edit(false); return; }
    if (this.#pick) { this.#pickKey(e); return; }
    if (e.key !== ' ' || e.altKey || e.ctrlKey || e.metaKey) return;
    const tile = e.target.closest?.(TILE);
    if (!tile || this.#zone(tile) !== 'home') return;
    e.preventDefault();
    this.#pick = tile;
    tile.classList.add('lifted');
    this.#say('picked', this.#name(tile));
  };

  // the arrow keys move the picked icon one cell (the items in its way are pushed, DeskGrid.js), Enter or Space keeps it there, Escape puts it back
  #pickKey(e) {
    const tile = this.#pick;
    if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); this.#layout(); this.#unpick(); return; }
    const step = { ArrowRight: [1, 0], ArrowLeft: [-1, 0], ArrowDown: [0, 1], ArrowUp: [0, -1] }[e.key];
    if (step) {
      e.preventDefault();
      const a = this.#area(), els = this.#items(), unit = this.#unit(tile);
      const list = this.#picked ?? arrange(els, a, true);
      const me = list.find((i) => i.el === unit);
      if (!me) return;
      const next = place(list, clamp({ ...me, col: me.col + step[0], row: me.row + step[1], page: me.page + (me.col + step[0] >= COLS ? 1 : me.col + step[0] < 0 ? -1 : 0), ...(me.col + step[0] >= COLS ? { col: 0 } : me.col + step[0] < 0 ? { col: COLS - 1 } : {}) }, a.cols, a.rows), a.cols, a.rows, a.pages);
      if (!next) return;
      this.#picked = next;
      show(els, next, a, { animate: true });
      const at = next.find((i) => i.el === unit);
      this.#fav.scrollTo({ left: at.page * this.#fav.clientWidth, behavior: 'smooth' });
      return;
    }
    if (e.key !== 'Enter' && e.key !== ' ') return;
    e.preventDefault();
    e.stopPropagation();
    const list = this.#picked;
    this.#unpick();
    if (!list) return;
    keep(list);
    this.#saveGrid(list);
    this.#say('moved', this.#name(tile));
    tile.focus();
  }

  // the focus leaves the home screen: a pick is let go; the window loses the focus or the page is hidden: a drag ends where it is (nothing is dropped)
  #focusout = (e) => { if (this.#pick && !this.contains(e.relatedTarget)) this.#unpick(); };
  #lost = () => { if (this.#drag || this.#press) this.#end(); };
  #hidden = () => { if (document.hidden) this.#lost(); };

  #unpick() { this.#pick?.classList.remove('lifted'); this.#pick = null; this.#picked = null; }

  #say(key, name) {
    this.#live ??= this.appendChild(h('div', { class: 'sr-only', role: 'status', 'aria-live': 'polite' }));
    this.#live.textContent = word(this, key).replace('{name}', name);
  }

  // ---- the change ----

  /** An icon dropped on <over> (see #target; none: nothing happens). */
  #drop(drag, over) {
    if (!over) return;
    const { tile, zone, ids } = drag;
    const id = tile.dataset.app;
    const home = (name, at) => ({ kind: 'home', value: id, name, at, apps: ids.home, pins: ids.dock });
    const folderOfPanel = () => { const panel = tile.closest('.fo'); return this.#folderButtons().map((b) => this.#folder(b)).find((f) => f.panel === panel); };
    const leave = () => { const f = folderOfPanel(); const rest = f ? f.apps.filter((a) => a !== id) : []; if (rest.length === 1) ids.home = [...ids.home, ...rest]; return f ? [{ kind: 'folder', name: f.name, apps: f.apps.filter((a) => a !== id) }] : []; };
    let steps = [];
    let structural = true;

    if (over.kind === 'remove') {
      if (zone === 'dock') steps = [home('off-dock')];
      else if (zone === 'home') { steps = [home('off-home')]; this.#unit(tile).remove(); structural = false; this.#layout(); }
      else if (zone === 'panel') steps = leave();
      else return;
    } else if (over.kind === 'dock') {
      steps = [...(zone === 'panel' ? leave() : []), home('dock', over.at)];
    } else if (over.kind === 'cell') {
      // an icon from the drawer, the dock or a folder lands on the home screen at the cell under the finger: it becomes a favourite, and the items it covers are pushed to the nearest free cells (DeskGrid.js)
      if (zone === 'home') return;
      const a = this.#area();
      const next = place(arrange(this.#items(), a, true), { id, kind: 'app', app: id, w: 1, h: 1, ...over.spot }, a.cols, a.rows, a.pages);
      if (!next) return;
      steps = [...(zone === 'panel' ? leave() : []), home('home', ids.home.length), { kind: 'icons', icons: payload(next) }];
    } else if (over.kind === 'folder' || over.kind === 'panel') {
      const button = over.button;
      if (!button) return;
      const f = this.#folder(button);
      if (zone === 'panel' && folderOfPanel()?.panel === f.panel) return;
      steps = [...(zone === 'panel' ? leave() : []), { kind: 'folder', name: f.name, apps: [...f.apps.filter((a) => a !== id), id] }, ...(zone === 'home' ? [home('off-home')] : [])];
    }
    if (!steps.length) return;
    this.#send(steps, structural);
  }

  #newName() {
    const base = word(this, 'folderName') || 'Folder';
    const taken = new Set(this.#folderButtons().map((b) => fold(this.#folder(b).name)));
    let name = base;
    for (let n = 2; taken.has(fold(name)); n++) name = `${base} ${n}`;
    return name;
  }

  /** The steps go to the desk one after the other; what changed in structure (a new place, a folder) shows when the page is written again. */
  #send(steps, structural) {
    const url = this.dataset.save;
    if (!url) return;
    this.#queue = this.#queue.then(async () => {
      let ok = true;
      for (const step of steps) {
        try {
          const r = await fetch(url, { method: 'POST', credentials: 'same-origin', headers: { 'Content-Type': 'application/json', 'X-Base': '1' }, body: JSON.stringify(step) });
          if (!r.ok) { ok = false; break; }
        } catch { ok = false; break; }
      }
      if (!ok) location.reload();                                 // the server's picture is the true one
      else if (structural) await this.#refresh();
    });
  }

  /** The page is fetched again (this address, this origin) and the parts a change touches are put in place of the old ones: the home grid, the folders' panels and the dock; nothing else moves. SEC-05: the one fragment() makes the nodes. */
  async #refresh() {
    try {
      const answer = await fetch(location.href, { credentials: 'same-origin', headers: { Accept: 'text/html' } });
      if (!answer.ok || new URL(answer.url).origin !== location.origin) throw new Error('status ' + answer.status);
      await styled(answer);
      const incoming = fragment(await answer.text()).querySelector('b-home');
      const fav = incoming?.querySelector('.l-fav');
      const dock = incoming?.querySelector('.l-dock');
      if (!fav || !dock) throw new Error('no launcher');
      const panels = [...incoming.querySelectorAll('.fo')].filter((p) => !p.closest('.l-drawer'));
      for (const p of [...this.querySelectorAll('.fo')]) if (!p.closest('.l-drawer')) p.remove();
      this.#fav.replaceWith(fav);
      this.#dock.replaceWith(dock);
      let after = this.#scroller;
      for (const p of panels) { after.after(p); after = p; }
      this.#watch?.disconnect();
      this.#watch?.observe(fav);
      this.#layout();
      this.#unpick();
      this.#decorate();
    } catch { location.reload(); }
  }
}

customElements.define('b-home', BHome);
