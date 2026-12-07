// <b-desk class="d-desk" data-save="/api/desk">: the windows of the desktop (decision 390, SHELL-03). The server writes the desk and its windows where this device left them and every program as a link; this adds what a link
// cannot do: a program the host lists (a link with data-frame) opens in a window of the desk, a window moves by its title bar, resizes from its edges and corners, snaps to the left or right half (drag to the edge, or Alt+Shift+Left/Right),
// goes to the dock (minimise), fills the work area (maximise, double click on the title bar) and closes; the dock shows a dot for every open program; the layout is kept per device (POST /api/desk, debounced). Without this script
// nothing is lost: the links open in their own tab (PAGE-01). Windows are made by cloning the server's template and set with createElement and textContent, never from markup (SEC-05); places are set through the style object, which the
// policy allows (SEC-02). One window per program, at most MAX windows (on a phone at most PHONE_MAX: the oldest leaves the recents like on Android). The switcher (Switch.js, decision 395) shows the windows as thumbnails and cards by classes
// of this element and calls the few public methods below; a frame that moves in the document is loaded again, so no window is ever moved out of the work area.
const MAX = 20;
const PHONE_MAX = 6;            // the programs a phone keeps alive at once
const PHONE = '(max-width: 599px)';
const SWITCHING = ['sw-over', 'sw-cards'];     // the modes in which a window is a thumbnail or a card: it is not moved, resized or snapped
const EDGE = 14;                // px from the edge of the work area that snaps a dragged window
const SLOP = 4;                 // px a press must move before it is a drag
const STEP = 0.05;              // the keys move and resize in steps of 5 % of the work area
const SAVE_AFTER = 600;         // ms after the last change
const Z0 = 5;                   // the lowest z-index of a window; the dock and the menu bar stand at 20
const Z1 = 19;
const SANDBOX = 'allow-scripts allow-same-origin allow-forms allow-popups allow-popups-to-escape-sandbox allow-downloads allow-modals';
const EDGES = ['n', 's', 'e', 'w', 'ne', 'nw', 'se', 'sw'];
const STATES = ['min', 'max', 'left', 'right'];

// an address a program is shown at: absolute, https or http (the policy of the page then decides which origins are framed)
const web = (href) => { try { const p = new URL(href).protocol; return p === 'https:' || p === 'http:'; } catch { return false; } };

const clamp = (v, lo, hi) => Math.min(Math.max(v, lo), Math.max(lo, hi));
const pct = (v) => (Math.round(v * 1000) / 10) + '%';
const round3 = (v) => Math.round(v * 1000) / 1000;

class BDesk extends HTMLElement {
  #work = null;
  #name = null;                 // the name of the program in front, in the menu bar
  #home = '';                   // what it said before a window was in front
  #hint = null;                 // the preview of a snap
  #timer = 0;
  #drag = null;

  get #all() { return [...this.querySelectorAll('.d-work > .d-win')]; }

  connectedCallback() {
    this.#work = this.querySelector('.d-work');
    this.#name = this.querySelector('.d-bar span.d-mb > b');
    this.#home = this.#name?.textContent ?? '';
    if (!this.#work) return;
    this.addEventListener('click', this.#click);
    this.addEventListener('dblclick', this.#dblclick);
    this.addEventListener('pointerdown', this.#pointerdown, true);
    this.addEventListener('keydown', this.#key);
    addEventListener('pagehide', this.#leave);
    // a phone keeps few programs alive: what is over the cap (the oldest first, the order the server wrote) is let go
    if (matchMedia(PHONE).matches) for (const win of this.#all.slice(0, Math.max(0, this.#all.length - PHONE_MAX))) win.remove();
    for (const win of this.#all) this.#adopt(win);
    const front = this.#all.find((w) => w.classList.contains('focus')) ?? this.#all.filter((w) => this.#state(w) !== 'min').at(-1);
    if (front) this.#focus(front, false);
    this.#dock();
  }

  disconnectedCallback() {
    this.removeEventListener('click', this.#click);
    this.removeEventListener('dblclick', this.#dblclick);
    this.removeEventListener('pointerdown', this.#pointerdown, true);
    this.removeEventListener('keydown', this.#key);
    removeEventListener('pagehide', this.#leave);
    clearTimeout(this.#timer);
  }

  // ---- what the switcher may ask (Switch.js) ----

  /** the windows of the desk in the order they were made */
  windows() { return this.#all; }

  /** a window to the front (a window in the dock comes back) */
  raise(win) { this.#focus(win); }

  /** closes a window like its close button */
  closeWindow(win) { this.#close(win); }

  /** a link of a program the host lists: its window comes to the front or is made; false: nothing was done */
  openLink(link) { return this.#open(link); }

  get #switching() { return SWITCHING.some((m) => this.classList.contains(m)); }

  // ---- what a window is ----

  #state(win) { return STATES.find((s) => win.classList.contains('st-' + s)) ?? 'normal'; }

  #setState(win, state) {
    for (const s of STATES) win.classList.remove('st-' + s);
    if (state !== 'normal') win.classList.add('st-' + state);
    if (state !== 'min') this.#live(win);
  }

  // the place a window has when it is normal (the classes of the server and what this script set after them are both the custom properties)
  #geom(win) {
    const css = getComputedStyle(win);
    const f = (name, d) => { const v = parseFloat(css.getPropertyValue(name)); return Number.isFinite(v) ? v / 100 : d; };
    return { x: f('--wx', 0.05), y: f('--wy', 0.05), w: f('--ww', 0.4), h: f('--wh', 0.5) };
  }

  #place(win, g) {
    win.style.setProperty('--wx', pct(g.x));
    win.style.setProperty('--wy', pct(g.y));
    win.style.setProperty('--ww', pct(g.w));
    win.style.setProperty('--wh', pct(g.h));
  }

  #adopt(win) {
    const bar = win.querySelector('.d-wbar');
    if (bar) bar.tabIndex = 0;
    if (!win.querySelector('.d-rs')) {
      for (const edge of EDGES) {
        const handle = document.createElement('span');
        handle.className = 'd-rs';
        handle.dataset.edge = edge;
        win.append(handle);
      }
    }
    if (this.#state(win) !== 'min') this.#live(win);
  }

  // a program the host lists is shown in its window: an iframe with the address of the window (the policy of this page frames exactly the listed origins)
  #live(win) {
    const body = win.querySelector('.d-wbody');
    const href = win.dataset.href ?? '';
    if (!body || !win.hasAttribute('data-frame') || body.querySelector('iframe') || !web(href)) return;
    const frame = document.createElement('iframe');
    frame.src = href;
    frame.title = win.getAttribute('aria-label') ?? '';
    frame.setAttribute('sandbox', SANDBOX);
    frame.referrerPolicy = 'no-referrer';
    body.replaceChildren(frame);
    win.classList.add('live');
  }

  // ---- order and focus ----

  #focus(win, save = true) {
    if (this.#state(win) === 'min') this.#setState(win, 'normal');
    const others = this.#all.filter((w) => w !== win).sort((a, b) => (parseInt(a.style.zIndex, 10) || Z0) - (parseInt(b.style.zIndex, 10) || Z0));
    others.forEach((w, i) => { w.classList.remove('focus'); w.style.zIndex = String(Math.min(Z0 + i, Z1 - 1)); });
    win.classList.add('focus');
    win.style.zIndex = String(Math.min(Z0 + others.length, Z1));
    this.#sync(save);
  }

  // after a window left or went to the dock: the one that is highest and open takes the focus
  #next() {
    const open = this.#all.filter((w) => this.#state(w) !== 'min').sort((a, b) => (parseInt(a.style.zIndex, 10) || Z0) - (parseInt(b.style.zIndex, 10) || Z0));
    if (open.length) this.#focus(open.at(-1));
    else this.#sync(true);
  }

  // the name in the menu bar, the dots in the dock, and the layout to keep
  #sync(save) {
    const front = this.#all.find((w) => w.classList.contains('focus') && this.#state(w) !== 'min');
    if (this.#name) this.#name.textContent = front?.getAttribute('aria-label') || this.#home;
    this.#dock();
    if (save) {
      clearTimeout(this.#timer);
      this.#timer = setTimeout(() => this.#save(false), SAVE_AFTER);
    }
  }

  #dock() {
    const open = new Map(this.#all.map((w) => [w.dataset.app, w]));
    const items = this.querySelectorAll('.d-dock a.d-dk[data-app]');
    const seen = new Set();
    for (const item of items) {
      const id = item.dataset.app;
      if (open.has(id)) { item.setAttribute('data-running', ''); seen.add(id); } else item.removeAttribute('data-running');
      if (item.hasAttribute('data-extra') && !open.has(id)) item.remove();
    }
    const room = this.querySelector('.d-dock .d-open');
    if (!room) return;
    for (const [id, win] of open) {
      if (seen.has(id) || !id) continue;
      // a program that is open and not pinned: its item stands at the end of the dock while the window is open
      const a = document.createElement('a');
      a.className = 'd-dk';
      a.href = win.dataset.href ?? '';
      a.target = '_blank';
      a.rel = 'noopener noreferrer';
      const name = win.getAttribute('aria-label') ?? '';
      a.setAttribute('aria-label', name);
      a.title = name;
      a.dataset.app = id;
      a.setAttribute('data-frame', '');
      a.setAttribute('data-extra', '');
      a.setAttribute('data-running', '');
      const icon = win.querySelector('.d-wbar img');
      if (icon) a.append(icon.cloneNode(true));
      room.append(a);
    }
  }

  async #save(leaving) {
    const url = this.dataset.save;
    this.#timer = 0;
    if (!url) return;
    const windows = this.#all.map((w) => {
      const g = this.#geom(w);
      return { app: w.dataset.app, href: w.dataset.href, x: round3(g.x), y: round3(g.y), w: round3(g.w), h: round3(g.h), state: this.#state(w) };
    });
    try {
      await fetch(url, { method: 'POST', credentials: 'same-origin', keepalive: leaving, headers: { 'Content-Type': 'application/json', 'X-Base': '1' }, body: JSON.stringify({ kind: 'windows', windows }) });
    } catch { /* the layout is kept the next time; nothing to tell the person */ }
  }

  #leave = () => { if (this.#timer) { clearTimeout(this.#timer); this.#save(true); } };

  // ---- opening ----

  // a link of a program the host lists: its window comes to the front, or is made. False: nothing was done, the link works as it is (a new tab).
  #open(link) {
    const id = link.dataset.app;
    const href = link.getAttribute('href') ?? '';
    const have = this.#all.find((w) => w.dataset.app === id);
    if (have) { this.#focus(have); return true; }
    const template = this.querySelector('template#d-wtpl');      // by its id: the grid's folder forms are templates too
    if (!id || !template || !web(href)) return false;
    if (this.#all.length >= (matchMedia(PHONE).matches ? PHONE_MAX : MAX)) {
      // a phone lets the oldest program go (the lowest one), a desktop refuses the window
      if (!matchMedia(PHONE).matches) return false;
      [...this.#all].sort((a, b) => (parseInt(a.style.zIndex, 10) || Z0) - (parseInt(b.style.zIndex, 10) || Z0))[0]?.remove();
    }
    const win = document.importNode(template.content.firstElementChild, true);
    const name = link.getAttribute('aria-label') || link.textContent.trim();
    win.setAttribute('aria-label', name);
    win.dataset.app = id;
    win.dataset.href = href;
    const label = win.querySelector('.d-wbar b');
    if (label) label.textContent = name;
    const icon = win.querySelector('.d-wbar img');
    const source = link.querySelector('img')?.getAttribute('src');
    if (icon && source) icon.setAttribute('src', source);
    const open = win.querySelector('.d-wbar a.menu-item');
    if (open) { open.setAttribute('href', href); open.setAttribute('target', '_blank'); open.setAttribute('rel', 'noopener noreferrer'); }
    const n = this.#all.length % 6;
    this.#place(win, { x: 0.06 + n * 0.03, y: 0.05 + n * 0.04, w: 0.6, h: 0.72 });
    this.#work.append(win);
    this.#adopt(win);
    this.#focus(win);
    return true;
  }

  #close(win) {
    win.remove();
    this.#next();
  }

  #toggleMax(win) {
    this.#setState(win, this.#state(win) === 'max' ? 'normal' : 'max');
    this.#focus(win);
  }

  // ---- the events ----

  #click = (e) => {
    const act = e.target.closest('[data-act]');
    const win = e.target.closest('.d-work > .d-win');
    if (act && win) {
      e.preventDefault();
      if (act.dataset.act === 'close') this.#close(win);
      else if (act.dataset.act === 'min') { this.#setState(win, 'min'); win.classList.remove('focus'); this.#next(); }
      else if (act.dataset.act === 'max') this.#toggleMax(win);
      return;
    }
    const link = e.target.closest('a[data-frame]');
    if (!link || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
    if (this.#open(link)) {
      e.preventDefault();
      link.closest('[popover]')?.hidePopover?.();
    }
  };

  #dblclick = (e) => {
    if (this.#switching) return;
    const bar = e.target.closest('.d-wbar');
    if (bar && !e.target.closest('button, a, summary, .menu')) this.#toggleMax(bar.closest('.d-win'));
  };

  #pointerdown = (e) => {
    if (e.pointerType === 'mouse' && e.button !== 0) return;
    if (this.#switching) return;      // a thumbnail or a card is chosen, not moved (Switch.js)
    const win = e.target.closest('.d-work > .d-win');
    if (!win) return;
    if (!win.classList.contains('focus')) this.#focus(win);
    const handle = e.target.closest('.d-rs');
    if (handle) { this.#start(e, win, 'resize', handle.dataset.edge); return; }
    if (e.target.closest('.d-wbar') && !e.target.closest('button, a, summary, .menu')) this.#start(e, win, 'move', '');
  };

  #key = (e) => {
    if (this.#switching) return;
    const bar = e.target.closest?.('.d-wbar');
    const win = bar?.closest('.d-win');
    if (!win) return;
    if (e.altKey && e.shiftKey && ['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown'].includes(e.key)) {
      e.preventDefault();
      const state = this.#state(win);
      if (e.key === 'ArrowLeft') this.#setState(win, state === 'right' ? 'normal' : 'left');
      else if (e.key === 'ArrowRight') this.#setState(win, state === 'left' ? 'normal' : 'right');
      else if (e.key === 'ArrowUp') this.#setState(win, 'max');
      else if (state === 'normal') { this.#setState(win, 'min'); win.classList.remove('focus'); this.#next(); return; }
      else this.#setState(win, 'normal');
      this.#focus(win);
      return;
    }
    // plain arrows on the title bar move the window, with Shift they resize it (the keyboard's way to do what the pointer does)
    if (e.target !== bar || this.#state(win) !== 'normal' || e.altKey || e.ctrlKey || e.metaKey) return;
    const dx = e.key === 'ArrowLeft' ? -STEP : e.key === 'ArrowRight' ? STEP : 0;
    const dy = e.key === 'ArrowUp' ? -STEP : e.key === 'ArrowDown' ? STEP : 0;
    if (!dx && !dy) return;
    e.preventDefault();
    const g = this.#geom(win);
    const rect = this.#work.getBoundingClientRect();
    if (e.shiftKey) {
      g.w = clamp(g.w + dx, Math.min(320, rect.width * 0.9) / rect.width, 1 - g.x);
      g.h = clamp(g.h + dy, Math.min(200, rect.height * 0.9) / rect.height, 1 - g.y);
    } else {
      g.x = clamp(g.x + dx, 0, 1 - g.w);
      g.y = clamp(g.y + dy, 0, 1 - g.h);
    }
    this.#place(win, g);
    this.#sync(true);
  };

  // ---- moving and resizing ----

  #show(kind) {
    if (!this.#hint) {
      this.#hint = document.createElement('div');
      this.#hint.className = 'd-snap';
      this.#work.append(this.#hint);
    }
    this.#hint.className = 'd-snap' + (kind ? ' ' + kind : '');
  }

  #start(e, win, mode, edge) {
    if (this.#drag) return;
    e.preventDefault();
    const rect = this.#work.getBoundingClientRect();
    const from = { x: e.clientX, y: e.clientY };
    const was = this.#state(win);
    const bar = win.getBoundingClientRect();
    const grab = bar.width ? (e.clientX - bar.left) / bar.width : 0.5;
    let base = this.#geom(win);
    const minW = Math.min(320, rect.width * 0.9) / rect.width;
    const minH = Math.min(200, rect.height * 0.9) / rect.height;
    let started = false;
    let snap = null;

    const move = (m) => {
      if (!started) {
        if (Math.hypot(m.clientX - from.x, m.clientY - from.y) < SLOP) return;
        started = true;
        this.classList.add('dragging');
        // a snapped or filling window is taken out under the pointer, by the same share of its width where it was held
        if (mode === 'move' && was !== 'normal') {
          this.#setState(win, 'normal');
          base = { ...base, x: clamp((m.clientX - rect.left) / rect.width - base.w * grab, 0, 1 - base.w), y: clamp((m.clientY - rect.top) / rect.height, 0, 1 - base.h) };
          from.x = m.clientX; from.y = m.clientY;
          this.#place(win, base);
          return;
        }
      }
      const dx = (m.clientX - from.x) / rect.width;
      const dy = (m.clientY - from.y) / rect.height;
      if (mode === 'move') {
        this.#place(win, { ...base, x: clamp(base.x + dx, 0, 1 - base.w), y: clamp(base.y + dy, 0, 1 - base.h) });
        const px = m.clientX - rect.left;
        snap = px <= EDGE ? 'left' : px >= rect.width - EDGE ? 'right' : m.clientY - rect.top <= EDGE ? 'max' : null;
        this.#show(snap);
        return;
      }
      let { x, y, w, h } = base;
      if (edge.includes('e')) w = clamp(base.w + dx, minW, 1 - base.x);
      if (edge.includes('s')) h = clamp(base.h + dy, minH, 1 - base.y);
      if (edge.includes('w')) { x = clamp(base.x + dx, 0, base.x + base.w - minW); w = base.x + base.w - x; }
      if (edge.includes('n')) { y = clamp(base.y + dy, 0, base.y + base.h - minH); h = base.y + base.h - y; }
      this.#place(win, { x, y, w, h });
    };

    const end = (cancelled) => {
      removeEventListener('pointermove', move);
      removeEventListener('pointerup', up);
      removeEventListener('pointercancel', cancel);
      removeEventListener('keydown', esc, true);
      this.classList.remove('dragging');
      this.#show(null);
      this.#drag = null;
      if (!started) return;
      if (cancelled) { this.#setState(win, was); this.#place(win, this.#geomOf(base)); } else if (mode === 'move' && snap) this.#setState(win, snap);
      this.#sync(true);
    };
    const up = () => end(false);
    const cancel = () => end(true);
    const esc = (k) => { if (k.key === 'Escape') { k.preventDefault(); end(true); } };
    this.#drag = { win };
    addEventListener('pointermove', move);
    addEventListener('pointerup', up);
    addEventListener('pointercancel', cancel);
    addEventListener('keydown', esc, true);
  }

  #geomOf(g) { return { x: g.x, y: g.y, w: g.w, h: g.h }; }
}

customElements.define('b-desk', BDesk);
