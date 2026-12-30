// <b-widgets data-save="/api/desk" data-done="Done">: the widget tiles of the desk and of a phone's home (SHELL-04, decisions 402 and 900). The server writes every tile with its cells and its context menu (the sizes and remove: forms without
// script), so nothing here is needed to use them. The tiles are items of the ONE free grid of the wall or the home pages (GridMove.js, DeskGrid.js: an app, a folder and a widget each lie in cells, anywhere). This adds the editing (the owner,
// 22 Dec: move, size and remove a widget smoothly): the pencil on a tile or its menu (desktop), a finger held on a widget or the editing of the home screen (phone) starts it; every tile then gets a cover over its frame (the frame of another app
// takes every press inside it), a round X that removes it and a corner that sizes it. A tile dragged by its cover follows the pointer, a white-glass box shows its cells and the icons, folders and widgets around it slide out of its way; the corner sizes
// it in cells, any W x H up to the whole area, with the true cells in the box ("4 × 2"). Every change is sent to POST /api/desk (header X-Base, this origin): the layout of all items (kind "icons") or a removal (kind "widget"). "Done", Escape or a press
// beside the widgets ends the editing. Made with createElement only (SEC-05).
import { dragGesture } from './Drag.js';
import { place, clamp, sizeQuery } from './DeskGrid.js';
import { deskAs } from './DeskAs.js';
import { gridEls, wallArea, arrange, show, keep, saveGrid, showBox, moveOnGrid } from './GridMove.js';

const HOLD = 360;             // ms a finger holds a widget before it lifts (as an icon, Home.js)

const el = (tag, cls, attrs = {}) => { const n = document.createElement(tag); n.className = cls; for (const [k, v] of Object.entries(attrs)) n.setAttribute(k, v); return n; };

class BWidgets extends HTMLElement {
  #done = null;
  #home = null;
  #watch = null;

  connectedCallback() {
    this.addEventListener('click', this.#click);
    this.addEventListener('submit', this.#submit);
    this.addEventListener('pointerdown', this.#down);
    addEventListener('keydown', this.#key);
    addEventListener('pointerdown', this.#outside, true);
    // a phone: the editing of the home screen is the editing of its widgets too
    this.#home = this.closest('b-home');
    if (this.#home) {
      this.#watch = new MutationObserver(() => this.edit(this.#home.classList.contains('editing')));
      this.#watch.observe(this.#home, { attributes: true, attributeFilter: ['class'] });
    }
  }

  disconnectedCallback() {
    removeEventListener('keydown', this.#key);
    removeEventListener('pointerdown', this.#outside, true);
    this.#watch?.disconnect();
  }

  #tiles() { return [...this.querySelectorAll(':scope > .wg[data-widget]')]; }
  #meta(tile) { return tile.querySelector('.wg-meta')?.dataset ?? {}; }

  get editing() { return this.classList.contains('editing'); }

  /** starts or ends the editing */
  edit(on) {
    if (on === this.editing) return;
    this.classList.toggle('editing', on);
    for (const n of this.querySelectorAll('.wg-cover, .wg-rm, .wg-size')) n.remove();
    this.#done?.remove();
    this.#done = null;
    if (!on) { if (this.#home?.classList.contains('editing')) this.#home.edit?.(false); return; }
    for (const tile of this.#tiles()) {
      const name = tile.querySelector('.wg-frame')?.title || tile.querySelector('.wg-link b')?.textContent || '';
      tile.append(el('div', 'wg-cover', { 'aria-hidden': 'true' }), el('button', 'wg-rm', { type: 'button', 'aria-label': name, title: name }));
      tile.append(el('span', 'wg-size', { 'aria-hidden': 'true' }));
    }
    if (!this.#home) {
      this.#done = el('button', 'btn btn-primary wg-done', { type: 'button' });
      this.#done.textContent = this.dataset.done || 'OK';
      this.append(this.#done);
    }
  }

  #click = (e) => {
    if (e.target.closest?.('.wg-grip[data-act="edit"], .menu a[href="#wedit"]')) { e.preventDefault(); e.target.closest('details')?.removeAttribute('open'); this.#start(); return; }
    if (e.target.closest?.('.wg-done')) { e.preventDefault(); this.edit(false); return; }
    const rm = e.target.closest?.('.wg-rm');
    if (rm) { e.preventDefault(); this.#remove(rm.closest('.wg')); }
  };

  // the editing of a phone is the home screen's (its "Done" ends both); a desktop has its own
  #start() { if (this.#home?.edit) this.#home.edit(true); else this.edit(true); }

  #key = (e) => { if (e.key === 'Escape' && this.editing && !this.#home) this.edit(false); };

  // a press beside the widgets ends the editing of the desk (the phone ends it with the home screen's own "Done")
  #outside = (e) => { if (this.editing && !this.#home && !this.contains(e.target)) this.edit(false); };

  #down = (e) => {
    if (!this.editing) { this.#hold(e); return; }
    if (e.pointerType === 'mouse' && e.button !== 0) return;
    const size = e.target.closest?.('.wg-size');
    const cover = e.target.closest?.('.wg-cover');
    if (!size && !cover) return;
    e.preventDefault();
    e.stopPropagation();
    const tile = e.target.closest('.wg');
    if (size) this.#resize(e, tile); else this.#move(e, tile);
  };

  // a finger held on a widget starts the editing and carries the widget on at once, like an icon; a frame of another app takes its own presses, so this works on the parts of the tile outside a frame
  #hold(e) {
    const tile = e.pointerType === 'mouse' ? null : e.target.closest?.('.wg');
    const g = tile && !e.target.closest('.menu') ? this.#grid() : null;
    if (g) moveOnGrid(e, { ...g, el: tile, hold: HOLD, onStart: () => this.#start(), onDrop: (list) => this.#save(list) });
  }

  // a size chosen in the menu, or "Remove": done here at once, the page is not written again (without script the form posts it); a step of a preset is two cells: small 2 x 2, medium 4 x 2, large 4 x 4
  #submit = (e) => {
    const f = e.target;
    const tile = f.closest?.('.wg');
    if (!tile || f.elements.kind?.value !== 'widget') return;
    const size = /^(\d+)x(\d+)$/.exec(f.elements.size?.value ?? '');
    const g = this.#grid();
    if (f.elements.on?.value === '0') { e.preventDefault(); this.#remove(tile); return; }
    if (!size || !g) return;
    e.preventDefault();
    f.closest('details')?.removeAttribute('open');
    const els = g.els(), a = g.area();
    const start = arrange(els, a, g.phone);
    const me = start.find((i) => i.el === tile);
    const next = me && place(start, clamp({ ...me, w: 2 * size[1], h: 2 * size[2] }, a.cols, a.rows), a.cols, a.rows, a.pages);
    if (!next) return;
    show(els, next, a, { animate: true });
    this.#sized(tile, next, me);
    for (const b of tile.querySelectorAll('.menu [aria-checked], .menu [aria-current]')) { const on = b.closest('form') === f; if (b.hasAttribute('aria-checked')) b.setAttribute('aria-checked', String(on)); else if (!on) b.removeAttribute('aria-current'); }
  };

  // the tile has new cells: they are kept, and the widget's frame is asked for them
  #sized(tile, list, was) {
    keep(list);
    const now = list.find((i) => i.el === tile);
    const m = this.#meta(tile);
    const frame = tile.querySelector('.wg-frame');
    if (frame && m.src && now && (now.w !== was.w || now.h !== was.h)) frame.src = deskAs(m.src + sizeQuery(now.w, now.h));
    this.#save(list);
  }

  // the grid the tiles lie in (decision 900): the wall's (.d-icons) or the phone's home pages (b-home gives it); a page without one (the catalogue's showcase) does not move its tiles
  #grid() {
    if (this.#home?.grid) return this.#home.grid();
    const box = this.closest('.d-icons');
    return box ? { els: () => gridEls(box), area: () => wallArea(box), phone: false } : null;
  }

  // a tile follows the pointer by its cover; a white-glass box shows its cells and the others (icons, folders, widgets) slide out of its way; the layout of every item is kept at the drop
  #move(e, tile) {
    const g = this.#grid();
    if (!g) return;
    moveOnGrid(e, { ...g, el: tile, hold: 0, onDrop: (list) => this.#save(list) });
  }

  // the corner: the tile is sized in cells, any width and height from 1 x 1 up to the whole area; a box with the true cells ("4 × 2") shows what it takes and the items in its way slide aside; at the drop the frame is asked for the new cells
  #resize(e, tile) {
    const g = this.#grid();
    if (!g) return;
    const els = g.els();
    const start = arrange(els, g.area(), g.phone);
    const me = start.find((i) => i.el === tile);
    if (!me) return;
    const r0 = tile.getBoundingClientRect();
    const cw = r0.width / me.w, ch = r0.height / me.h;
    let result = start, cells = { w: me.w, h: me.h };
    dragGesture(e, {
      hold: 0,
      onStart: () => tile.classList.add('sizing'),
      onMove: (p) => {
        const a = g.area();
        const w = Math.max(1, Math.min(a.cols, Math.round((r0.width + p.dx) / cw))), h = Math.max(1, Math.min(a.rows, Math.round((r0.height + p.dy) / ch)));
        const next = place(start, clamp({ ...me, w, h }, a.cols, a.rows), a.cols, a.rows, a.pages);
        if (!next) return;
        const at = next.find((i) => i.el === tile);
        showBox(a.rect(at.page, at.col, at.row, at.w, at.h), `${at.w} × ${at.h}`);
        if (at.w !== cells.w || at.h !== cells.h || next.some((i, n) => i.col !== result[n]?.col || i.row !== result[n]?.row || i.page !== result[n]?.page)) { cells = { w: at.w, h: at.h }; result = next; show(els, next, a, { animate: true }); }
      },
      onEnd: (_p, cancelled) => {
        showBox(null);
        tile.classList.remove('sizing');
        if (cancelled) { show(els, start, g.area(), { animate: true }); return; }
        this.#sized(tile, result, me);
      },
    });
  }

  #save(list) { saveGrid(this.dataset.save, list); }

  #remove(tile) {
    if (!tile) return;
    const m = this.#meta(tile);
    tile.remove();
    const g = this.#grid();
    if (g) { const list = arrange(g.els(), g.area(), g.phone); keep(list); this.#save(list); }
    this.#post({ kind: 'widget', value: m.app, widget: m.wid, on: false });
  }

  async #post(body, leaving = false) {
    const url = this.dataset.save;
    if (!url) return;                                           // the catalogue's demo keeps no desk
    try {
      const r = await fetch(url, { method: 'POST', credentials: 'same-origin', keepalive: leaving, headers: { 'Content-Type': 'application/json', 'X-Base': '1' }, body: JSON.stringify(body) });
      if (!r.ok && !leaving) location.reload();                 // the server's picture is the true one
    } catch { /* offline: the next change tries again */ }
  }
}

customElements.define('b-widgets', BWidgets);
