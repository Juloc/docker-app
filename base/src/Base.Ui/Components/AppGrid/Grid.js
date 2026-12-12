// <b-grid data-save="/api/desk">: the app grid with folders the person arranges (decision 392, KIT-04, SHELL-03). The server writes the grid, its folders (a popover each) and two small forms that arrange folders without script;
// this adds the drag and drop of a phone's launcher: a tile dropped on a tile makes a folder of both, on a folder it joins, dragged out of an open folder it leaves, and a favourite or a tile of a folder goes to the place it is dropped at.
// A folder of fewer than two apps dissolves. The mouse drags after a few pixels; a finger holds for a moment first (a swipe still scrolls), and pointer events are the one code path for both. The keyboard: Space picks a tile up, the
// arrow keys choose the place, Enter drops it, Escape cancels. What changes is the order of the favourites and the folders, sent to POST /api/desk (kinds "order" and "folders", header X-Base, this origin, debounced); a grid
// without data-save (the catalogue's demo) only changes the page in front of the person. No markup is made from text: nodes are made with createElement and textContent (dom.js, SEC-05), the ghost of a dragged tile is a popover
// so it is above an open folder.
import { h, word } from './dom.js';

const SLOP = 6;            // px a mouse must move before a press is a drag
const HOLD = 360;          // ms a finger holds before the tile lifts (the context menu comes at 500)
const SAVE_AFTER = 600;    // ms after the last change
const TILE = 'a.tl[data-app]';

const fold = (s) => s.trim().toLowerCase();
const same = (a, b) => a.length === b.length && a.every((v, i) => v === b[i]);

class BGrid extends HTMLElement {
  #press = null;            // a pointer is down on a tile: { tile, x, y, touch, timer, started }
  #drag = null;             // a tile is lifted: { tile, ghost, over: { kind, el } | null, x, y }
  #pick = null;             // a tile picked up by the keyboard
  #swallow = false;
  #timer = 0;
  #sent = null;             // the favourites as last saved
  #n = 0;
  #live = null;
  #infos = new Map();       // app id -> { id, name, icon, href, blank }
  #units = new Map();       // app id -> the element of its tile in the grid (with its context menu) while it is not in a folder

  connectedCallback() {
    this.#read();
    this.#sent = this.#favourites();
    this.addEventListener('pointerdown', this.#down);
    this.addEventListener('click', this.#click, true);
    this.addEventListener('keydown', this.#key);
    this.addEventListener('dragstart', this.#nodrag);
    this.addEventListener('contextmenu', this.#menu, true);
    this.addEventListener('touchmove', this.#touchmove, { passive: false });
    addEventListener('pagehide', this.#leave);
  }

  disconnectedCallback() {
    this.removeEventListener('pointerdown', this.#down);
    this.removeEventListener('click', this.#click, true);
    this.removeEventListener('keydown', this.#key);
    this.removeEventListener('dragstart', this.#nodrag);
    this.removeEventListener('contextmenu', this.#menu, true);
    this.removeEventListener('touchmove', this.#touchmove);
    removeEventListener('pagehide', this.#leave);
    this.#end();
    clearTimeout(this.#timer);
  }

  // ---- what the grid is: read from the markup the server wrote ----

  get #rest() { return this.querySelector('.grid-apps'); }
  get #fav() { return this.querySelector('.grid-fav'); }

  #unit(tile) { return tile.parentElement?.classList.contains('d-tile') ? tile.parentElement : tile; }

  #zone(tile) { return tile.closest('.fo') ? 'folder' : tile.closest('.grid-fav') ? 'fav' : 'rest'; }

  #info(tile) {
    return { id: tile.dataset.app, name: tile.querySelector('span:last-child')?.textContent ?? tile.dataset.app, icon: tile.querySelector('.ico'), href: tile.getAttribute('href') ?? '/', blank: tile.target === '_blank' };
  }

  #read() {
    for (const tile of this.querySelectorAll(TILE)) {
      const info = this.#info(tile);
      if (!this.#infos.has(info.id)) this.#infos.set(info.id, info);
      if (this.#zone(tile) !== 'folder') this.#units.set(info.id, this.#unit(tile));
    }
  }

  #favourites() { return [...(this.#fav?.querySelectorAll(TILE) ?? [])].map((t) => t.dataset.app); }

  #buttons() { return [...(this.#rest?.querySelectorAll(':scope > button.folder') ?? [])]; }

  #panel(button) { return this.querySelector('#' + CSS.escape(button.getAttribute('popovertarget') ?? '')); }

  /** The folders as the markup holds them now, in order: name, apps and the elements. */
  #folders() {
    return this.#buttons().map((button) => {
      const panel = this.#panel(button);
      return { button, panel, name: panel?.querySelector('.ft')?.textContent ?? '', apps: [...(panel?.querySelectorAll(TILE) ?? [])].map((t) => t.dataset.app) };
    });
  }

  // ---- drag with a pointer ----

  #nodrag = (e) => { if (e.target.closest?.(TILE)) e.preventDefault(); };

  #menu = (e) => { if (this.#press || this.#drag) { e.preventDefault(); e.stopImmediatePropagation(); } };

  #touchmove = (e) => { if (this.#drag) e.preventDefault(); };

  #click = (e) => { if (this.#swallow) { e.preventDefault(); e.stopPropagation(); } };

  #down = (e) => {
    if (this.#drag || this.#press || this.#pick || (e.pointerType === 'mouse' && e.button !== 0)) return;
    const tile = e.target.closest?.(TILE);
    if (!tile || !this.contains(tile)) return;
    const touch = e.pointerType !== 'mouse';
    if (touch && this.closest('b-home')) return;                     // on a phone's home screen the launcher (Home.js) carries a held app to the home screen
    const press = { tile, sx: e.clientX, sy: e.clientY, x: e.clientX, y: e.clientY, touch, timer: 0, started: false };
    this.#press = press;
    if (touch) press.timer = setTimeout(() => this.#lift(press, press.x, press.y), HOLD);
    addEventListener('pointermove', this.#move);
    addEventListener('pointerup', this.#up);
    addEventListener('pointercancel', this.#cancel);
    addEventListener('keydown', this.#esc, true);
  };

  #move = (e) => {
    const press = this.#press;
    if (!press) return;
    press.x = e.clientX; press.y = e.clientY;
    if (!this.#drag) {
      const far = Math.hypot(e.clientX - press.sx, e.clientY - press.sy);
      if (!press.touch && far > SLOP) this.#lift(press, e.clientX, e.clientY);
      else if (press.touch && far > SLOP * 2) this.#end();          // a swipe: the page scrolls, nothing lifts
      return;
    }
    this.#follow(e.clientX, e.clientY);
  };

  #up = (e) => {
    const drag = this.#drag;
    if (!drag) { this.#end(); return; }
    const over = this.#target(e.clientX, e.clientY, drag.tile);
    const side = over?.el ? this.#side(over.el, e.clientX) : 'after';
    this.#end();
    this.#drop(drag.tile, over, side);
  };

  #cancel = (e) => { if (e.isTrusted) this.#end(); };         // my own pointercancel (sent to the context menu) is not the browser's

  #esc = (e) => { if (e.key === 'Escape' && this.#drag) { e.preventDefault(); e.stopPropagation(); this.#end(); } };

  /** The tile lifts: a ghost follows the pointer, the tile is dimmed; the context menu of the tile must not open now. */
  #lift(press, x, y) {
    if (this.#press !== press || this.#drag) return;
    press.started = true;
    const icon = press.tile.querySelector('.ico');
    const ghost = h('div', { class: 'grid-ghost', popover: 'manual' }, icon ? icon.cloneNode(true) : null);       // the themed icon (decision 468) is copied, not drawn from text
    this.append(ghost);
    ghost.showPopover();
    this.#drag = { tile: press.tile, ghost, over: null };
    press.tile.classList.add('lifted');
    this.classList.add('dragging');
    this.#swallow = true;
    if (press.touch) press.tile.dispatchEvent(new PointerEvent('pointercancel', { bubbles: true }));
    this.#follow(x, y);
  }

  #follow(x, y) {
    const drag = this.#drag;
    drag.ghost.style.transform = `translate(${Math.round(x - 26)}px, ${Math.round(y - 26)}px)`;
    const over = this.#target(x, y, drag.tile);
    if (drag.over?.el !== over?.el) {
      drag.over?.el.classList.remove('drop');
      over?.el.classList.add('drop');
    }
    drag.over = over;
  }

  /** What is under the pointer that a tile may be dropped on: a tile, a folder's button, an open folder's panel; or null. */
  #target(x, y, tile) {
    const el = document.elementFromPoint(x, y);
    if (!el || !this.contains(el)) return null;
    const other = el.closest(TILE);
    if (other && other !== tile) return { kind: 'tile', el: other };
    const button = el.closest('button.folder');
    if (button) return { kind: 'folder', el: button };
    const panel = el.closest('.fo');
    if (panel) return { kind: 'panel', el: panel };
    return null;
  }

  #side(el, x) { const r = el.getBoundingClientRect(); return x < r.left + r.width / 2 ? 'before' : 'after'; }

  #end() {
    clearTimeout(this.#press?.timer);
    removeEventListener('pointermove', this.#move);
    removeEventListener('pointerup', this.#up);
    removeEventListener('pointercancel', this.#cancel);
    removeEventListener('keydown', this.#esc, true);
    const drag = this.#drag;
    this.#press = null;
    this.#drag = null;
    if (drag) {
      drag.over?.el.classList.remove('drop');
      drag.tile.classList.remove('lifted');
      try { drag.ghost.hidePopover(); } catch { /* already gone */ }
      drag.ghost.remove();
      this.classList.remove('dragging');
      setTimeout(() => { this.#swallow = false; }, 60);          // the click that ends a mouse drag on the same tile
    }
  }

  // ---- keyboard ----

  #places() { return [...this.querySelectorAll(TILE + ', button.folder')].filter((el) => el.offsetParent !== null || el.closest('.fo')?.matches(':popover-open')); }

  #key = (e) => {
    if (this.#pick) { this.#pickKey(e); return; }
    if (e.key !== ' ' || e.altKey || e.ctrlKey || e.metaKey) return;
    const tile = e.target.closest?.(TILE);
    if (!tile) return;
    e.preventDefault();
    this.#pick = tile;
    tile.classList.add('lifted');
    this.#say('picked', this.#info(tile).name);
  };

  #pickKey(e) {
    const tile = this.#pick;
    const places = this.#places();
    const at = places.indexOf(document.activeElement);
    if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); this.#unpick(); return; }
    if (['ArrowRight', 'ArrowDown', 'ArrowLeft', 'ArrowUp'].includes(e.key)) {
      e.preventDefault();
      const step = e.key === 'ArrowRight' || e.key === 'ArrowDown' ? 1 : -1;
      places[Math.min(Math.max(at + step, 0), places.length - 1)]?.focus();
      return;
    }
    if (e.key !== 'Enter' && e.key !== ' ') return;
    e.preventDefault();
    e.stopPropagation();
    const el = document.activeElement;
    const over = el === tile || !el || !this.contains(el) ? null : el.matches(TILE) ? { kind: 'tile', el } : el.matches('button.folder') ? { kind: 'folder', el } : null;
    const side = over?.el && this.#zone(tile) === 'fav' && over.el.matches(TILE) || over?.el?.matches(TILE) ? this.#order(tile, over.el) : 'after';
    const id = tile.dataset.app;
    this.#unpick();
    if (over) { this.#drop(tile, over, side); this.querySelector(`${TILE}[data-app="${CSS.escape(id)}"]`)?.focus(); }
  }

  /** With no pointer a tile takes the place of the one it is dropped on: before it when it came from after it, else after. */
  #order(tile, target) {
    const all = [...this.querySelectorAll(TILE)];
    return all.indexOf(tile) > all.indexOf(target) ? 'before' : 'after';
  }

  #unpick() { this.#pick?.classList.remove('lifted'); this.#pick = null; }

  #say(key, name) {
    this.#live ??= this.appendChild(h('div', { class: 'sr-only', role: 'status', 'aria-live': 'polite' }));
    this.#live.textContent = word(this, key).replace('{name}', name);
  }

  // ---- the change ----

  /** A tile dropped on <over> (a tile, a folder's button or an open folder's panel; none: out) at its <side>. */
  #drop(tile, over, side) {
    const id = tile.dataset.app;
    const zone = this.#zone(tile);
    const model = this.#folders().map((f) => ({ ...f, apps: [...f.apps] }));
    const out = () => { for (const f of model) f.apps = f.apps.filter((a) => a !== id); };
    const into = (folder, before) => {
      out();
      const at = before ? folder.apps.indexOf(before.dataset.app) : -1;
      const index = at < 0 ? folder.apps.length : side === 'after' ? at + 1 : at;
      folder.apps.splice(index, 0, id);
    };
    const folderOf = (el) => model.find((f) => f.panel === el.closest('.fo') || f.button === el);

    if (!over) {
      if (zone !== 'folder') return;
      out();                                                         // dragged out of its folder
    } else if (over.kind === 'tile') {
      const target = over.el;
      const tz = this.#zone(target);
      if (tz === 'folder') {
        const folder = folderOf(target);
        if (folder) into(folder, target);
      } else if (zone === 'folder') out();
      else if (zone === 'fav' && tz === 'fav') { this.#moveFav(tile, target, side); this.#save(); return; }
      else {
        const name = this.#newName(model);
        const other = target.dataset.app;
        for (const f of model) f.apps = f.apps.filter((a) => a !== id && a !== other);
        model.push({ button: null, panel: null, name, apps: [other, id] });
      }
    } else {
      const folder = folderOf(over.el);
      if (!folder || (zone === 'folder' && folder.panel === tile.closest('.fo'))) return;
      if (over.kind === 'folder') { out(); folder.apps.push(id); } else into(folder, null);
    }
    this.#show(model.filter((f) => f.apps.length >= 2));
    this.#say('moved', this.#info(tile).name);
    this.#save();
  }

  #newName(model) {
    const base = word(this, 'folderName') || 'Folder';
    const taken = new Set(model.map((f) => fold(f.name)));
    let name = base;
    for (let n = 2; taken.has(fold(name)); n++) name = `${base} ${n}`;
    return name;
  }

  #moveFav(tile, target, side) {
    const row = this.#fav;
    const a = this.#unit(tile);
    const b = this.#unit(target);
    row.insertBefore(a, side === 'before' ? b : b.nextSibling);
  }

  /** Makes the markup the folders in <model> (name, apps, and the button and panel it already has, if any); the tiles of apps in a folder leave the grid, the others come back to it. */
  #show(model) {
    const wasOpen = new Set(this.#folders().filter((f) => f.panel?.matches(':popover-open')).map((f) => f.panel));
    const inFolder = new Set(model.flatMap((f) => f.apps));
    const kept = new Set(model.map((f) => f.button).filter(Boolean));
    for (const old of this.#folders()) if (!kept.has(old.button)) { old.panel?.remove(); old.button.remove(); }

    // the tiles: an app in a folder leaves the grid (a favourite stays in its row), an app that left a folder comes back
    const favs = new Set(this.#favourites());
    for (const [id, unit] of this.#units) if (!favs.has(id) && inFolder.has(id) && unit.isConnected) unit.remove();
    for (const id of this.#infos.keys()) {
      if (favs.has(id) || inFolder.has(id)) continue;
      let unit = this.#units.get(id);
      if (!unit) { unit = this.#plain(this.#infos.get(id)); this.#units.set(id, unit); }
      if (!unit.isConnected) this.#place(unit);
    }

    // the folders, in order: the buttons first in the grid, the panels after it
    let anchor = null;
    const fresh = [];
    for (const f of model) {
      if (!f.button) { f.panel = this.#makePanel(); f.button = this.#makeButton(f.panel); fresh.push(f); }
      this.#fill(f);
      this.#rest.insertBefore(f.button, anchor ? anchor.nextSibling : this.#rest.firstChild);
      anchor = f.button;
    }
    let after = this.#rest;
    for (const f of model) { after.after(f.panel); after = f.panel; }
    for (const f of model) if (wasOpen.has(f.panel)) f.panel.showPopover();
  }

  #place(unit) {
    const name = fold(unit.querySelector(TILE)?.querySelector('span:last-child')?.textContent ?? unit.textContent);
    const rows = [...this.#rest.children].filter((c) => !c.matches('button.folder'));
    const next = rows.find((c) => fold((c.matches(TILE) ? c : c.querySelector(TILE))?.querySelector('span:last-child')?.textContent ?? '').localeCompare(name, undefined, { sensitivity: 'base' }) > 0);
    this.#rest.insertBefore(unit, next ?? null);
  }

  #tile(info) {
    return h('a', { class: 'tl', href: info.href, target: info.blank ? '_blank' : null, rel: info.blank ? 'noopener noreferrer' : null, 'data-app': info.id },
      info.icon ? info.icon.cloneNode(true) : null, h('span', { text: info.name }));
  }

  /** The tile of an app that was only in a folder when the page was written: it has no context menu until the page is written again. */
  #plain(info) { return this.#tile(info); }

  #makePanel() {
    const panel = h('div', { class: 'fo', id: `fo-g${++this.#n}-${Math.random().toString(36).slice(2, 7)}`, popover: '' }, h('div', { class: 'ft' }), h('div', { class: 'tiles' }));
    const form = this.querySelector('template.fo-tpl')?.content.firstElementChild?.cloneNode(true);
    if (form) panel.append(form);
    return panel;
  }

  #makeButton(panel) {
    return h('button', { class: 'tl folder', type: 'button', popovertarget: panel.id }, h('span', { class: 'ico fold' }), h('span'));
  }

  /** The folder's name, face, tiles and form follow its apps. */
  #fill(f) {
    f.panel.querySelector('.ft').textContent = f.name;
    f.button.lastElementChild.textContent = f.name;
    f.button.querySelector('.fold').replaceChildren(...f.apps.slice(0, 4).map((id) => this.#infos.get(id)?.icon?.cloneNode(true)).filter(Boolean));
    f.panel.querySelector('.tiles').replaceChildren(...f.apps.map((id) => this.#tile(this.#infos.get(id))));
    const form = f.panel.querySelector('.fo-edit form');
    if (!form) return;
    form.elements.was.value = f.name;
    form.elements.name.value = f.name;
    for (const box of form.querySelectorAll('input[name="apps"]')) box.checked = f.apps.includes(box.value);
  }

  // ---- keeping it ----

  #save() {
    clearTimeout(this.#timer);
    this.#timer = setTimeout(() => this.#send(false), SAVE_AFTER);
  }

  #leave = () => { if (this.#timer) { clearTimeout(this.#timer); this.#send(true); } };

  async #send(leaving) {
    this.#timer = 0;
    const url = this.dataset.save;
    const folders = this.#folders().map((f) => ({ name: f.name, apps: f.apps }));
    const order = this.#favourites();
    // the forms of the other folders follow the apps that moved
    for (const f of this.#folders()) this.#syncForms(f);
    if (!url) return;
    const post = (body) => fetch(url, { method: 'POST', credentials: 'same-origin', keepalive: leaving, headers: { 'Content-Type': 'application/json', 'X-Base': '1' }, body: JSON.stringify(body) });
    try {
      const ok = (await post({ kind: 'folders', folders })).ok;
      if (ok && !same(order, this.#sent)) { const r = await post({ kind: 'order', apps: order }); if (r.ok) this.#sent = order; }
      if (!ok && !leaving) location.reload();                      // the server's picture is the true one
    } catch { /* offline: the next change tries again */ }
  }

  #syncForms(f) {
    const form = f.panel?.querySelector('.fo-edit form');
    if (!form) return;
    for (const box of form.querySelectorAll('input[name="apps"]')) box.checked = f.apps.includes(box.value);
  }
}

customElements.define('b-grid', BGrid);
