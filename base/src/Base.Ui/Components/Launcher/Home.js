// <b-home class="launcher" data-save="/api/desk">: the home screen of a phone arranged like the Pixel launcher (decision 469, SHELL-03). The server writes the whole launcher and it works without this
// (PAGE-01: the apps open, the app menu "⋯" and the forms of the folders change the desk); this adds what a hand does:
//   - hold an icon: it lifts and its menu opens; move the finger and the menu closes and the icon follows (a mouse drags after a few pixels, without a hold);
//   - drop between icons: the order changes; on an icon: a folder of both; on a folder: it joins; on the dock: it is pinned (a full dock swaps with the icon under the finger); the "Remove" target at the top takes the
//     icon from the home screen only (it is never uninstalled); an icon of the dock dragged up onto the home screen leaves the dock;
//   - hold an app in the drawer: the drawer closes and the icon is carried onto the home screen;
//   - a swipe up on the home screen opens the drawer, a swipe down at the top of the drawer closes it (not from the strip at the bottom edge, which Switch.js uses for the open apps).
// What it sends to POST /api/desk (this origin, header X-Base): kind "home" (an app, where it goes, the place, and the favourites and dock as they were shown, so the first arrangement of a desk makes the shown apps the
// favourites) and kind "folder" (a folder's name and its apps). Each change is sent as it is made, one after the other. No markup is made from text: nodes are made with createElement and textContent (dom.js, SEC-05).
import { h, word, fragment, styled } from './dom.js';
import { openMenuAt } from './menu-at.js';

const SLOP = 6;            // px a mouse must move before a press is a drag, and a held finger before it drags
const HOLD = 360;          // ms a finger holds before the icon lifts
const SWIPE = 72;          // px of a swipe up that opens the drawer
const TILE = 'a.tl[data-app]';
const fold = (s) => s.trim().toLowerCase();

class BHome extends HTMLElement {
  #press = null;            // a pointer is down on an icon: { tile, zone, sx, sy, x, y, touch, timer, held }
  #drag = null;             // an icon is lifted: { tile, zone, ghost, over, menu }
  #pick = null;             // an icon picked up by the keyboard
  #swallow = false;
  #swipe = null;            // a finger on the home screen: { x, y, top, scroll }
  #queue = Promise.resolve();
  #live = null;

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
    this.#end();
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
  #homeUnits() { return [...(this.#fav?.children ?? [])].filter((c) => !c.matches('button.folder')); }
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

  #click = (e) => { if (this.#swallow) { e.preventDefault(); e.stopPropagation(); } };

  #down = (e) => {
    this.#unpick();                                                       // a pick of the keyboard does not block the pointer
    if (this.#drag || this.#press || (e.pointerType === 'mouse' && e.button !== 0)) return;
    const tile = e.target.closest?.(TILE);
    if (!tile || !this.contains(tile)) return;
    const zone = this.#zone(tile);
    const touch = e.pointerType !== 'mouse';
    if (!zone) return;
    const press = { id: e.pointerId, tile, zone, sx: e.clientX, sy: e.clientY, x: e.clientX, y: e.clientY, touch, timer: 0, held: false };
    this.#press = press;
    if (touch) press.timer = setTimeout(() => this.#hold(press), HOLD);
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

  /** The menu of an icon, when it has one. */
  #details(tile) { return tile.closest('b-context')?.querySelector(':scope > b-menu > details') ?? null; }

  /** A finger held an icon for a moment: from the drawer it is carried, elsewhere it lifts and its menu opens (the Pixel does both). */
  #hold(press) {
    if (this.#press !== press || this.#drag) return;
    press.held = true;
    this.#swallow = true;
    press.tile.dispatchEvent(new PointerEvent('pointercancel', { bubbles: true }));       // the context menu's own timer must not open a second menu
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
    this.#drag = { tile: press.tile, zone: press.zone, ghost, over: null, ids: { home: this.#ids(this.#homeUnits()), dock: this.#ids(this.#dockUnits()) } };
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
    this.#room(over);
  }

  /** The icons slide aside to open the gap under the finger (the Pixel does): the row of the home grid, or the dock. Only a transform, so the drop can still land where the gap is. */
  #room(over) {
    const drag = this.#drag;
    const grid = over?.kind === 'gap' ? this.#fav : over?.kind === 'dock' && over.free ? this.#dock : null;
    for (const box of [this.#fav, this.#dock]) if (box !== grid) this.#slide(box, null);
    if (grid) this.#slide(grid, over.at, drag);
  }

  /** Puts the children of a box in the places they would have with a gap at <at> (null: back where they are). */
  #slide(box, at, drag) {
    if (!box) return;
    const kids = [...box.children];
    if (at === null) { for (const k of kids) if (k.style.transform) k.style.transform = ''; return; }
    const home = box === this.#fav;
    const own = this.#unit(drag.tile);
    const tiles = kids.filter((k) => !k.matches('button.folder') && k !== own);
    const rest = kids.filter((k) => k.matches('button.folder'));
    const order = [...tiles.slice(0, at), null, ...tiles.slice(at), ...rest];          // null: the gap
    const cells = this.#cells(box, kids, order.length, home);
    order.forEach((k, i) => {
      if (!k) return;
      const from = this.#rect(k);
      const to = cells[i];
      k.style.transform = `translate(${Math.round(to.x - from.x)}px, ${Math.round(to.y - from.y)}px)`;
    });
    if (box.contains(own) && own.style.transform) own.style.transform = '';
  }

  /** The place of an element as it lies without any transform: the grid's own, measured from the layout. */
  #rect(el) {
    const r = el.getBoundingClientRect();
    const m = new DOMMatrix(getComputedStyle(el).transform);
    return { x: r.left - m.m41, y: r.top - m.m42 };
  }

  /** The places of a grid of <n> cells: the ones its children have, and the next ones in the same rhythm (a gap of the next row). */
  #cells(box, kids, n, home) {
    const cols = home ? 4 : 4;
    const known = kids.map((k) => this.#rect(k));
    const w = known.length > 1 && known[1].y === known[0].y ? known[1].x - known[0].x : box.getBoundingClientRect().width / cols;
    const rowH = known.find((p) => p.y > known[0].y)?.y - known[0].y || (kids[0]?.getBoundingClientRect().height ?? 80) + 12;
    const left = known.length ? known[0].x : box.getBoundingClientRect().left;
    const top = known.length ? known[0].y : box.getBoundingClientRect().top;
    return Array.from({ length: n }, (_, i) => ({ x: left + (i % cols) * w, y: top + Math.floor(i / cols) * rowH }));
  }

  #mark(over, on) {
    if (!over) return;
    if (over.kind === 'remove' || over.kind === 'dock') over.el.classList.toggle('drop', on);
    else if (over.kind === 'tile' || over.kind === 'folder') over.el.classList.toggle('drop', on);
    else if (over.kind === 'gap' && over.near) over.near.classList.toggle(over.side === 'before' ? 'drop-before' : 'drop-after', on);
  }

  /** What is under the finger that an icon may be dropped on: the remove target, the dock, a folder, an icon (the middle of it), a gap between icons, or none. */
  #target(x, y, drag) {
    const remove = this.querySelector('.l-remove');
    const rr = remove.getBoundingClientRect();
    if (y < rr.bottom + 12 && x >= rr.left - 40 && x <= rr.right + 40) return { kind: 'remove', el: remove };
    const dock = this.#dock;
    const dr = dock.getBoundingClientRect();
    if (y >= dr.top - 8 && y <= dr.bottom + 8) {
      const others = this.#dockUnits().filter((u) => this.#tileOf(u) !== drag.tile);
      let at = others.filter((u) => { const r = u.getBoundingClientRect(); return x > r.left + r.width / 2; }).length;
      const under = others.findIndex((u) => { const r = u.getBoundingClientRect(); return x >= r.left && x <= r.right; });
      if (under >= 0) at = under;                                // a full dock swaps with the icon under the finger (the server knows)
      return { kind: 'dock', el: dock, at, free: others.length < 4 };
    }
    const panel = document.elementFromPoint(x, y)?.closest('.fo');
    if (panel && this.contains(panel) && !panel.closest('.l-drawer')) return { kind: 'panel', el: panel, button: this.#folderButtons().find((b) => this.#panel(b) === panel) };
    const fav = this.#fav;
    for (const button of this.#folderButtons()) {
      const r = button.getBoundingClientRect();
      if (x >= r.left && x <= r.right && y >= r.top && y <= r.bottom) return { kind: 'folder', el: button, button };
    }
    const units = this.#homeUnits().filter((u) => this.#tileOf(u) !== drag.tile);
    if (!units.length) return fav ? { kind: 'gap', near: null, side: 'after', at: 0 } : null;
    for (const u of units) {
      const r = u.getBoundingClientRect();
      if (x >= r.left && x <= r.right && y >= r.top && y <= r.bottom) {
        const rel = (x - r.left) / r.width;
        if (rel > 0.25 && rel < 0.75 && drag.zone !== 'dock') return { kind: 'tile', el: this.#tileOf(u) };
        const side = rel <= 0.5 ? 'before' : 'after';
        return { kind: 'gap', near: this.#tileOf(u), side, at: units.indexOf(u) + (side === 'after' ? 1 : 0) };
      }
    }
    // between the rows or beside the icons: the nearest icon, before it or after it
    let best = null;
    for (const u of units) {
      const r = u.getBoundingClientRect();
      const d = Math.hypot(x - (r.left + r.width / 2), y - (r.top + r.height / 2));
      if (!best || d < best.d) best = { u, d, r };
    }
    const side = x < best.r.left + best.r.width / 2 ? 'before' : 'after';
    return { kind: 'gap', near: this.#tileOf(best.u), side, at: units.indexOf(best.u) + (side === 'after' ? 1 : 0) };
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
    press?.tile.classList.remove('held');
    if (drag) {
      this.#mark(drag.over, false);
      for (const box of [this.#fav, this.#dock]) if (box) for (const k of box.children) { k.style.transition = 'none'; k.style.transform = ''; }
      requestAnimationFrame(() => { for (const box of [this.#fav, this.#dock]) if (box) for (const k of box.children) k.style.transition = ''; });
      drag.tile.classList.remove('lifted');
      try { drag.ghost.hidePopover(); } catch { /* already gone */ }
      drag.ghost.remove();
      this.classList.remove('dragging');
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
    if (this.#pick) { this.#pickKey(e); return; }
    if (e.key !== ' ' || e.altKey || e.ctrlKey || e.metaKey) return;
    const tile = e.target.closest?.(TILE);
    if (!tile || this.#zone(tile) !== 'home') return;
    e.preventDefault();
    this.#pick = tile;
    tile.classList.add('lifted');
    this.#say('picked', this.#name(tile));
  };

  #pickKey(e) {
    const tile = this.#pick;
    const places = this.#homeUnits().map((u) => this.#tileOf(u));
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
    const target = document.activeElement;
    this.#unpick();
    if (!target || target === tile || !places.includes(target)) return;
    const side = places.indexOf(tile) > places.indexOf(target) ? 'before' : 'after';
    const drag = { tile, zone: 'home', ids: { home: this.#ids(this.#homeUnits()), dock: this.#ids(this.#dockUnits()) } };
    const others = places.filter((t) => t !== tile);
    this.#drop(drag, { kind: 'gap', near: target, side, at: others.indexOf(target) + (side === 'after' ? 1 : 0) });
    tile.focus();
  }

  // the focus leaves the home screen: a pick is let go; the window loses the focus or the page is hidden: a drag ends where it is (nothing is dropped)
  #focusout = (e) => { if (this.#pick && !this.contains(e.relatedTarget)) this.#unpick(); };
  #lost = () => { if (this.#drag || this.#press) this.#end(); };
  #hidden = () => { if (document.hidden) this.#lost(); };

  #unpick() { this.#pick?.classList.remove('lifted'); this.#pick = null; }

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
      else if (zone === 'home') { steps = [home('off-home')]; this.#unit(tile).remove(); structural = false; }
      else if (zone === 'panel') steps = leave();
      else return;
    } else if (over.kind === 'dock') {
      steps = [...(zone === 'panel' ? leave() : []), home('dock', over.at)];
    } else if (over.kind === 'gap') {
      if (zone === 'dock' && !this.#fav) return;
      steps = [...(zone === 'panel' ? leave() : []), home('home', over.at)];
      if (zone === 'home' && over.near) {                    // a plain reorder is done in the page at once; the server keeps the same order
        const unit = this.#unit(tile);
        const near = this.#unit(over.near);
        this.#fav.insertBefore(unit, over.side === 'before' ? near : near.nextSibling);
        structural = false;
        this.#say('moved', this.#name(tile));
      }
    } else if (over.kind === 'tile') {
      const other = over.el.dataset.app;
      const name = this.#newName();
      steps = [...(zone === 'panel' ? leave() : []), { kind: 'folder', name, apps: [other, id] }, { ...home('off-home'), value: other }, ...(zone === 'home' ? [home('off-home')] : [])];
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
      const was = this.#fav.scrollTop;
      for (const p of [...this.querySelectorAll('.fo')]) if (!p.closest('.l-drawer')) p.remove();
      this.#fav.replaceWith(fav);
      this.#dock.replaceWith(dock);
      let after = this.#scroller;
      for (const p of panels) { after.after(p); after = p; }
      fav.scrollTop = was;
      this.#unpick();
    } catch { location.reload(); }
  }
}

customElements.define('b-home', BHome);
