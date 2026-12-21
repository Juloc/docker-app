// <b-desk class="d-desk" data-save="/api/desk">: the windows of the desktop (decision 390, SHELL-03). The server writes the desk and its windows where this device left them and every program as a link; this adds what a link
// cannot do: a program the host lists (a link with data-frame) opens in a window of the desk, a window moves by its title bar, resizes from its edges and corners, snaps like Windows 11 (drag to the left or right edge: a half; to a corner: a quarter; to the top: fills the work area; rest the pointer on the maximise button and the small picker of layouts shows halves,
// thirds and quarters; Alt+Shift+arrows step through the same places), goes to the taskbar (minimise), fills the work area (maximise, double click on the title bar) and closes; the taskbar (decision 500, D1) shows one icon per app with a dot when it has a window and a short bar when it is in front; a click on
// the icon of an app with one window brings it to the front or minimises it, with several windows it lists them above the icon (hover shows the list too); the layout is kept per device (POST /api/desk, debounced). Without this script
// nothing is lost: the links open in their own tab (PAGE-01). Windows are made by cloning the server's template and set with createElement and textContent, never from markup (SEC-05); places are set through the style object, which the
// policy allows (SEC-02). At most MAX windows (on a phone at most PHONE_MAX: the oldest leaves the recents like on Android). The switcher (Switch.js, decision 395) shows the windows as thumbnails and cards by classes of this element and
// calls the few public methods below. An app in a window may ask for another window of its own origin or set its title (decision 501, D3) through ONE message listener that takes a message only from that window's own frame and exact origin
// (DeskOpenFilter.js) and draws text only; a frame that moves in the document is loaded again, so no window is ever moved out of the work area.
import { acceptOpen, placeAllowed } from './DeskOpenFilter.js';

const MAX = 20;
const PHONE_MAX = 6;            // the programs a phone keeps alive at once
const PHONE = '(max-width: 599px)';
const SWITCHING = ['sw-over', 'sw-cards'];     // the modes in which a window is a thumbnail or a card: it is not moved, resized or snapped
const EDGE = 14;                // px from the edge of the work area that snaps a dragged window
const SLOP = 4;                 // px a press must move before it is a drag
const STEP = 0.05;              // the keys move and resize in steps of 5 % of the work area
const SAVE_AFTER = 600;         // ms after the last change
const Z0 = 5;                   // the lowest z-index of a window; the taskbar stands at 20
const Z1 = 19;
const SANDBOX = 'allow-scripts allow-same-origin allow-forms allow-popups allow-popups-to-escape-sandbox allow-downloads allow-modals';
const EDGES = ['n', 's', 'e', 'w', 'ne', 'nw', 'se', 'sw'];
const ZONES = ['left', 'right', 'tl', 'tr', 'bl', 'br', 'third1', 'third2', 'third3'];      // the places a window snaps to (the states of the server, DeskWindow.States)
const STATES = ['min', 'max', ...ZONES];
const CORNER = 56;              // px from a corner of the work area: a drag there snaps to a quarter
const PICK_AFTER = 400;         // ms the pointer rests on the maximise button before the layouts show

// an address a program is shown at: absolute, https or http (the policy of the page then decides which origins are framed)
const web = (href) => { try { const p = new URL(href, location.href).protocol; return p === 'https:' || p === 'http:'; } catch { return false; } };
// the address for a tab of its own: an address of this server carries ?nodesk=1, so the server does not lead the visit back to the desk (decision 503)
const apart = (href) => {
  try {
    const u = new URL(href, location.href);
    if (u.origin !== location.origin) return href;
    u.searchParams.set('nodesk', '1');
    return u.pathname + u.search + u.hash;
  } catch { return href; }
};

// a link's address as an absolute one (a relative address is one of this server)
const absolute = (href) => { try { return new URL(href, location.href).href; } catch { return href; } };

// case and accents folded, as the server's app search does (AppSearch.Fold)
const fold = (s) => s.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase().trim();

const clamp = (v, lo, hi) => Math.min(Math.max(v, lo), Math.max(lo, hi));
const pct = (v) => (Math.round(v * 1000) / 10) + '%';
const round3 = (v) => Math.round(v * 1000) / 1000;

class BDesk extends HTMLElement {
  #work = null;
  #hint = null;                 // the preview of a snap
  #timer = 0;
  #drag = null;
  #places = '';                 // the id of the app whose own places open as windows (data-places, decision 502); '' when the desk has none
  #deskPath = '';               // the path of this desk: it never opens inside a window
  #picker = null;               // the picker of snap layouts (.d-snaps), shown under the maximise button of #pickFor
  #pickFor = null;
  #pickTimer = 0;
  #list = null;                 // the list of the windows of one app above its icon in the taskbar (.d-wlist)
  #listFor = '';                // the app id the list shows
  #hover = 0;                   // timer of the hover that opens or closes the list
  #lastOpen = new WeakMap();    // window -> the time of its last request for a window (a flood of requests costs nothing more)

  get #all() { return [...this.querySelectorAll('.d-work > .d-win')]; }

  connectedCallback() {
    this.#work = this.querySelector('.d-work');
    if (!this.#work) return;
    this.addEventListener('click', this.#click);
    this.addEventListener('dblclick', this.#dblclick);
    this.addEventListener('pointerdown', this.#pointerdown, true);
    this.addEventListener('keydown', this.#key);
    this.addEventListener('pointerover', this.#over);
    this.addEventListener('toggle', this.#toggled, true);
    this.addEventListener('input', this.#find);
    this.addEventListener('pointerout', this.#out);
    addEventListener('click', this.#outside, true);
    addEventListener('pagehide', this.#leave);
    addEventListener('message', this.#message);
    // a phone keeps few programs alive: what is over the cap (the oldest first, the order the server wrote) is let go
    if (matchMedia(PHONE).matches) for (const win of this.#all.slice(0, Math.max(0, this.#all.length - PHONE_MAX))) win.remove();
    for (const win of this.#all) this.#adopt(win);
    this.#picker = this.querySelector('.d-snaps');
    this.#places = this.dataset.places ?? '';
    this.#deskPath = this.dataset.deskPath ?? '';
    const front = this.#all.find((w) => w.classList.contains('focus')) ?? this.#all.filter((w) => this.#state(w) !== 'min').at(-1);
    if (front) this.#focus(front, false);
    this.#dock();
    if (this.#places) {
      document.addEventListener('click', this.#placeClick);
      const open = this.dataset.open;
      if (open) this.#deepLink(open);
    }
  }

  disconnectedCallback() {
    this.removeEventListener('click', this.#click);
    this.removeEventListener('dblclick', this.#dblclick);
    this.removeEventListener('pointerdown', this.#pointerdown, true);
    this.removeEventListener('keydown', this.#key);
    this.removeEventListener('pointerover', this.#over);
    this.removeEventListener('toggle', this.#toggled, true);
    this.removeEventListener('input', this.#find);
    this.removeEventListener('pointerout', this.#out);
    removeEventListener('click', this.#outside, true);
    removeEventListener('pagehide', this.#leave);
    removeEventListener('message', this.#message);
    clearTimeout(this.#timer);
    clearTimeout(this.#hover);
    clearTimeout(this.#pickTimer);
    document.removeEventListener('click', this.#placeClick);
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

  // a short fade-in for a window that opens or comes back from the taskbar; the class goes when the animation ends (and is not set on load)
  #arrive(win) {
    win.classList.remove('d-in');
    void win.offsetWidth;
    win.classList.add('d-in');
    setTimeout(() => win.classList.remove('d-in'), 300);
  }

  #setState(win, state) {
    if (state !== 'min' && win.classList.contains('st-min')) this.#arrive(win);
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
    frame.addEventListener('load', () => this.#follow(win, frame));
  }

  // the title of a window follows the title of the page it shows (decision 508): read on every load and when the page's <title> changes; a frame of another origin cannot be read and keeps what baseDesk.title says
  #follow(win, frame) {
    let doc = null;
    try { doc = frame.contentDocument; } catch { return; }
    if (!doc) return;
    const read = () => { const t = (doc.title ?? '').trim(); if (t && t !== win.dataset.title) this.#retitle(win, t); };
    read();
    const node = doc.querySelector('title');
    if (node) new MutationObserver(read).observe(node, { childList: true, characterData: true, subtree: true });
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

  // the taskbar, and the layout to keep
  #sync(save) {
    this.#dock();
    if (save) {
      clearTimeout(this.#timer);
      this.#timer = setTimeout(() => this.#save(false), SAVE_AFTER);
    }
  }

  // the title of a window: what the app set (decision 501), else the name of the app
  #titleOf(win) { return win.dataset.title || win.getAttribute('aria-label') || ''; }

  // ---- the taskbar (decision 500, D1) ----

  // the windows of a taskbar entry: those of its app id, and those that show the entry's own address (a window of an own place has the id of the desk's app, not of the pinned entry; same origin, and for this server the same path or one under it)
  #windowsOf(id) {
    const item = [...this.querySelectorAll('.d-dock a.d-dk[data-app]')].find((a) => a.dataset.app === id && !a.hasAttribute('data-extra'));
    return this.#all.filter((w) => w.dataset.app === id || (item && this.#shows(item, w)));
  }

  #shows(item, win) {
    try {
      const u = new URL(item.getAttribute('href') ?? '', location.href), v = new URL(win.dataset.href ?? '', location.href);
      if (v.origin !== u.origin) return false;
      if (u.origin !== location.origin) return true;
      const base = u.pathname.replace(/\/$/, '');
      return v.pathname === u.pathname || (base !== '' && v.pathname.startsWith(base + '/'));
    } catch { return false; }
  }

  // one icon per app: a dot when it has a window, the short bar when its window is in front, a count when it has several
  #mark(item, list, front) {
    if (list.length) item.setAttribute('data-running', ''); else item.removeAttribute('data-running');
    if (front && list.includes(front)) item.setAttribute('data-focused', ''); else item.removeAttribute('data-focused');
    if (list.length > 1) item.dataset.count = String(list.length); else delete item.dataset.count;
    const name = item.getAttribute('aria-label') ?? '';
    item.title = list.length === 1 ? this.#titleOf(list[0]) || name : name;
  }

  #dock() {
    const wins = this.#all;
    const front = wins.find((w) => w.classList.contains('focus') && this.#state(w) !== 'min');
    const room = this.querySelector('.d-dock .d-open');
    const seen = new Set(), covered = new Set();
    for (const item of this.querySelectorAll('.d-dock a.d-dk[data-app]')) {
      const extra = item.hasAttribute('data-extra');
      const list = this.#windowsOf(item.dataset.app).filter((w) => !extra || !covered.has(w));      // a window that a pinned entry shows gives no extra icon
      if (extra && !list.length) { item.remove(); continue; }
      this.#mark(item, list, front);
      seen.add(item.dataset.app);
      if (!item.hasAttribute('data-extra')) for (const w of list) covered.add(w);
    }
    if (room) {
      for (const win of wins) {
        const id = win.dataset.app;
        if (!id || seen.has(id) || covered.has(win)) continue;
        seen.add(id);
        // an app that is open and not pinned: its item stands at the end of the pinned ones while a window is open (the icon is a copy of the window's own, K01: an empty item is never made)
        const a = document.createElement('a');
        a.className = 'd-dk';
        a.href = win.dataset.href ?? '';
        a.target = '_blank';
        a.rel = 'noopener noreferrer';
        a.setAttribute('aria-label', win.getAttribute('aria-label') ?? '');
        a.dataset.app = id;
        a.setAttribute('data-frame', '');
        a.setAttribute('data-extra', '');
        const icon = win.querySelector('.d-wbar .ico');
        if (icon) a.append(icon.cloneNode(true)); else a.textContent = Array.from((win.getAttribute('aria-label') ?? '').trim())[0] ?? '';
        this.#mark(a, this.#windowsOf(id), front);
        room.append(a);
      }
    }
    this.#closeList();
  }

  // a click on the icon of an app that has windows: one window comes to the front, or goes to the taskbar when it is in front already; several: their list. False: the app has no window, the link opens one.
  #taskbar(item) {
    const id = item.dataset.app;
    const list = this.#windowsOf(id);
    if (!list.length) return false;
    if (list.length === 1) {
      const win = list[0];
      if (win.classList.contains('focus') && this.#state(win) !== 'min') { this.#setState(win, 'min'); win.classList.remove('focus'); this.#next(); } else this.#focus(win);
      return true;
    }
    if (this.#listFor === id && this.#list && !this.#list.hidden) this.#closeList(); else this.#showList(item, true);
    return true;
  }

  // the titles of an app's windows above its icon: text only (SEC-05)
  #showList(item, focus) {
    const id = item.dataset.app;
    const wins = this.#windowsOf(id);
    if (wins.length < 2) return;
    if (!this.#list) {
      this.#list = document.createElement('div');
      this.#list.className = 'd-wlist';
      this.#list.setAttribute('role', 'menu');
      this.#list.addEventListener('pointerleave', () => this.#later(() => this.#closeList()));
      this.#list.addEventListener('pointerenter', () => clearTimeout(this.#hover));
      this.append(this.#list);
    }
    const front = wins.find((w) => w.classList.contains('focus') && this.#state(w) !== 'min');
    const buttons = wins.map((win, i) => {
      const b = document.createElement('button');
      b.type = 'button';
      b.setAttribute('role', 'menuitem');
      b.dataset.win = String(i);
      if (win === front) b.setAttribute('aria-current', 'true');
      const t = document.createElement('span');
      t.textContent = this.#titleOf(win);
      if (this.#state(win) === 'min') b.classList.add('min');
      b.append(t);
      return b;
    });
    this.#list.replaceChildren(...buttons);
    this.#listFor = id;
    this.#list.hidden = false;
    const desk = this.getBoundingClientRect();
    const at = item.getBoundingClientRect();
    const w = this.#list.offsetWidth;
    this.#list.style.left = Math.round(clamp(at.left - desk.left + at.width / 2 - w / 2, 8, desk.width - w - 8)) + 'px';
    if (focus) buttons[0].focus();
  }

  #closeList() {
    clearTimeout(this.#hover);
    if (this.#list) this.#list.hidden = true;
    this.#listFor = '';
  }

  #later(fn) { clearTimeout(this.#hover); this.#hover = setTimeout(fn, 280); }

  // hovering the icon of an app with several windows shows the list, leaving it closes it a moment later
  #over = (e) => {
    if (e.pointerType === 'touch') return;
    const max = e.target.closest?.('.d-wc[data-act="max"]');
    if (max) { if (!this.#switching && this.#picker) this.#pickLater(max); return; }
    if (e.target.closest?.('.d-snaps')) { clearTimeout(this.#pickTimer); return; }
    const item = e.target.closest?.('.d-dock a.d-dk[data-app]');
    if (!item || this.#switching) return;
    if ((this.#listFor !== item.dataset.app || this.#list?.hidden) && this.#windowsOf(item.dataset.app).length > 1) this.#later(() => this.#showList(item, false));
    else clearTimeout(this.#hover);
  };

  #out = (e) => {
    if (e.pointerType === 'touch') return;
    if (e.target.closest?.('.d-wc[data-act="max"], .d-snaps')) {
      clearTimeout(this.#pickTimer);
      if (!e.relatedTarget?.closest?.('.d-wc[data-act="max"], .d-snaps')) this.#pickTimer = setTimeout(() => this.#closePicker(), 280);
      return;
    }
    if (e.target.closest?.('.d-dock a.d-dk[data-app]') && !e.relatedTarget?.closest?.('.d-wlist, .d-dock a.d-dk[data-app]')) this.#later(() => this.#closeList());
  };

  // ---- the start panel (K09) ----

  // the search field has the focus as soon as the panel opens, and what was typed before is gone when it closes
  #toggled = (e) => {
    const panel = e.target;
    if (!(panel instanceof HTMLElement) || panel.id !== 'd-start') return;
    const input = panel.querySelector('.grid-search input[name="q"]');
    if (!input) return;
    if (e.newState === 'open') input.focus();
    else if (input.value) { input.value = ''; this.#found(panel, ''); }
  };

  // the apps filter while typing: the tiles that match, from every row and folder, stand in one row of their own; the form still searches on the server (Enter)
  #find = (e) => {
    const input = e.target;
    if (!(input instanceof HTMLInputElement) || !input.matches('#d-start .grid-search input[name="q"]')) return;
    this.#found(input.closest('#d-start'), input.value);
  };

  #found(panel, text) {
    const grid = panel.querySelector('.grid');
    if (!grid) return;
    const q = fold(text);
    let box = grid.querySelector(':scope > .grid-found');
    if (!q) { box?.remove(); grid.classList.remove('finding'); return; }
    if (!box) { box = document.createElement('div'); box.className = 'tiles grid-found'; grid.append(box); }
    const seen = new Set();
    const hits = [];
    for (const a of grid.querySelectorAll('a.tl[href]')) {
      if (a.closest('.grid-found')) continue;
      const key = a.getAttribute('href') + '\n' + a.textContent;
      if (seen.has(key) || !fold(a.textContent + ' ' + (a.getAttribute('aria-label') ?? '')).includes(q)) continue;
      seen.add(key);
      hits.push(a.cloneNode(true));
    }
    box.replaceChildren(...hits);
    grid.classList.add('finding');
  }

  // ---- the picker of snap layouts (like the one of Windows 11 under the maximise button) ----

  // the pointer rests on the maximise button of a window: after a moment the layouts show under it; the zones are plain buttons the server wrote (every word is its)
  #pickLater(button) {
    clearTimeout(this.#pickTimer);
    if (this.#pickFor === button && !this.#picker.hidden) return;
    this.#pickTimer = setTimeout(() => {
      const win = button.closest('.d-work > .d-win');
      if (!win || this.#drag || this.#switching || !button.isConnected) return;
      this.#pickFor = button;
      const at = button.getBoundingClientRect();
      const desk = this.getBoundingClientRect();
      this.#picker.hidden = false;
      const w = this.#picker.offsetWidth;
      this.#picker.style.left = Math.round(clamp(at.left - desk.left + at.width / 2 - w / 2, 8, desk.width - w - 8)) + 'px';
      this.#picker.style.top = Math.round(at.bottom - desk.top + 6) + 'px';
    }, PICK_AFTER);
  }

  #closePicker() {
    clearTimeout(this.#pickTimer);
    if (this.#picker) this.#picker.hidden = true;
    this.#pickFor = null;
  }

  // a window into a place of the work area (a half, a third, a quarter)
  #snapTo(win, zone) {
    if (!ZONES.includes(zone)) return;
    this.#setState(win, zone);
    this.#focus(win);
  }

  // a press outside the taskbar and its list closes the list
  #outside = (e) => {
    if (this.#list && !this.#list.hidden && !e.target.closest?.('.d-wlist, .d-dock a.d-dk[data-app]')) this.#closeList();
  };

  // ---- the places of the app itself as windows (decision 502, D2) ----

  // a path of THIS server that may be a window: not this desk, not a door or the API (the server refuses the same on a deep link, DeskPlaces)
  #placeAt(href) {
    let u;
    try { u = new URL(href, location.href); } catch { return null; }
    if (u.origin !== location.origin || u.username || u.password) return null;
    if (!placeAllowed(u.pathname, this.#deskPath)) return null;
    return u.pathname + u.search + u.hash;
  }

  // a window of the app itself at <path>; one that shows it already comes to the front. Null: no room, or the address is no place
  #openPlace(href, title, symbol) {
    const path = this.#placeAt(href);
    if (!path || !this.#places) return null;
    const have = this.#all.find((w) => w.dataset.app === this.#places && absolute(w.dataset.href ?? '') === absolute(path));
    if (have) { if (title) this.#retitle(have, title); this.#focus(have); return have; }
    const name = this.dataset.placesName ?? '';
    const win = this.#make(this.#places, name, path, symbol ?? this.querySelector('template#d-ptpl')?.content.querySelector('.ico'));
    if (win && title) this.#retitle(win, title);
    return win;
  }

  // the symbol of the link a place was opened from (its own .ico, or the icon of a menu item in an .ico shell): the window and its taskbar item show it, not the app's; null when the link has none (decision 550)
  #symbolOf(a) {
    const own = a.querySelector('.ico');
    if (own) return own;
    const svg = a.querySelector('svg.icon');
    if (!svg) return null;
    const shell = document.createElement('span');
    shell.className = 'ico themed';
    shell.setAttribute('aria-hidden', 'true');
    shell.append(svg.cloneNode(true));
    return shell;
  }

  // ?open= of a deep link (decision 503): the desk of a phone shows no place as a window yet, so it sends the visit on to the page itself
  #deepLink(open) {
    if (matchMedia(PHONE).matches) {
      const path = this.#placeAt(open);
      if (path) location.replace(apart(path));      // nodesk=1 goes in the query, before a #hash (decision 509)
      return;
    }
    this.#openPlace(open, '');
    history.replaceState(null, '', location.pathname);      // the address is the desk's again: a reload does not open the window a second time
  }

  // a link to a place of this server, clicked in the desk, its panels or its menus, opens a window instead of leaving the desk
  #placeClick = (e) => {
    if (e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey || matchMedia(PHONE).matches || this.#switching) return;
    const a = e.target.closest?.('a[href]');
    if (!a || a.hasAttribute('data-frame') || a.hasAttribute('download') || (a.target && a.target !== '_self') || !a.closest('b-desk, .d-spot, .d-notices, .menu.d-menu')) return;
    if (!this.#openPlace(a.getAttribute('href') ?? '', (a.getAttribute('aria-label') || a.textContent || '').trim().replace(/\s+/g, ' '), this.#symbolOf(a))) return;
    e.preventDefault();
    for (const p of document.querySelectorAll('[popover]:popover-open')) p.hidePopover?.();
    document.querySelector('.d-spot[open]')?.close?.();
  };

  // ---- what an app in a window may ask (decision 501, D3) ----

  // the origin of the address a window shows (never taken from a message); '' when it has none
  #originOf(win) { try { return new URL(win.dataset.href ?? '', location.href).origin; } catch { return ''; } }

  #frameOf(win) { return win.querySelector(':scope > .d-wbody > iframe'); }

  #message = (e) => {
    if (matchMedia(PHONE).matches) return;      // the phone's desk is for a later round
    // the window is found by the source of the message: the frame this desk made, never a name in the message
    const win = this.#all.find((w) => { const f = this.#frameOf(w); return f && f.contentWindow && f.contentWindow === e.source; });
    if (!win) return;
    const ask = acceptOpen(e, this.#frameOf(win).contentWindow, this.#originOf(win));
    if (!ask) return;
    const now = Date.now();
    if (now - (this.#lastOpen.get(win) ?? 0) < 100) return;
    this.#lastOpen.set(win, now);
    if (ask.kind === 'title') this.#retitle(win, ask.title);
    else this.#openUrl(win, ask.url, ask.title);
  };

  // the title of a window: the bar and the taskbar's list show it; an empty one is the name of the app again
  #retitle(win, title) {
    if (title) win.dataset.title = title; else delete win.dataset.title;
    const label = win.querySelector('.d-wbar b');
    if (label) label.textContent = this.#titleOf(win);
    this.#dock();
  }

  // a new window of the app of <from> at an address of its origin; one that shows the same address already comes to the front instead
  #openUrl(from, url, title) {
    // an address of the desk's own origin (a window of an own place) is a place like any other: the same filter as a click on a link
    if (this.#originOf(from) === location.origin) { const path = this.#placeAt(url); if (!path) return null; url = absolute(path); }
    const have = this.#all.find((w) => w.dataset.app === from.dataset.app && absolute(w.dataset.href ?? '') === url);
    if (have) { if (title) this.#retitle(have, title); this.#focus(have); return have; }
    const win = this.#make(from.dataset.app, from.getAttribute('aria-label') ?? '', url, from.querySelector('.d-wbar .ico'));
    if (!win) return null;
    if (title) this.#retitle(win, title);
    return win;
  }

  // a window of this server is kept by its path (the server writes such a window back as a place of the app, decision 502)
  #kept(href) {
    try { const u = new URL(href, location.href); return u.origin === location.origin ? u.pathname + u.search + u.hash : href; } catch { return href; }
  }

  async #save(leaving) {
    const url = this.dataset.save;
    this.#timer = 0;
    if (!url) return;
    const windows = this.#all.map((w) => {
      const g = this.#geom(w);
      return { app: w.dataset.app, href: this.#kept(w.dataset.href ?? ''), x: round3(g.x), y: round3(g.y), w: round3(g.w), h: round3(g.h), state: this.#state(w) };
    });
    try {
      await fetch(url, { method: 'POST', credentials: 'same-origin', keepalive: leaving, headers: { 'Content-Type': 'application/json', 'X-Base': '1' }, body: JSON.stringify({ kind: 'windows', windows }) });
    } catch { /* the layout is kept the next time; nothing to tell the person */ }
  }

  #leave = () => { if (this.#timer) { clearTimeout(this.#timer); this.#save(true); } };

  // ---- opening ----

  // a link of a program the host lists: the window of the app comes to the front (the one that shows this address when the app has several), or is made. False: nothing was done, the link works as it is (a new tab).
  #open(link) {
    const id = link.dataset.app;
    const href = absolute(link.getAttribute('href') ?? '');
    const have = this.#windowsOf(id);
    if (have.length) { this.#focus(have.find((w) => absolute(w.dataset.href ?? '') === href) ?? have.at(-1)); return true; }
    const name = link.getAttribute('aria-label') || link.textContent.trim();
    return !!this.#make(id, name, href, link.querySelector('.ico'));
  }

  // a new window: the server's template, set by property (never markup). <icon> is the themed icon of the app (decision 468), copied. Null: no room, or no template (a page without windows of programs).
  #make(id, name, href, icon) {
    const template = this.querySelector('template#d-wtpl');      // by its id: the grid's folder forms are templates too
    if (!id || !template || !web(href)) return null;
    if (this.#all.length >= (matchMedia(PHONE).matches ? PHONE_MAX : MAX)) {
      // a phone lets the oldest program go (the lowest one), a desktop refuses the window
      if (!matchMedia(PHONE).matches) return null;
      [...this.#all].sort((a, b) => (parseInt(a.style.zIndex, 10) || Z0) - (parseInt(b.style.zIndex, 10) || Z0))[0]?.remove();
    }
    const win = document.importNode(template.content.firstElementChild, true);
    win.setAttribute('aria-label', name);
    win.dataset.app = id;
    win.dataset.href = href;
    const label = win.querySelector('.d-wbar b');
    if (label) label.textContent = name;
    const mark = win.querySelector('.d-wbar .ico');
    if (mark && icon) mark.replaceWith(icon.cloneNode(true));
    const open = win.querySelector('.d-wbar a.menu-item');
    if (open) { open.setAttribute('href', apart(href)); open.setAttribute('target', '_blank'); open.setAttribute('rel', 'noopener noreferrer'); }
    const n = this.#all.length % 6;
    this.#place(win, { x: 0.06 + n * 0.03, y: 0.05 + n * 0.04, w: 0.6, h: 0.72 });
    this.#work.append(win);
    this.#adopt(win);
    this.#focus(win);
    this.#arrive(win);
    return win;
  }

  #close(win) {
    const had = win.classList.contains('focus') || win.contains(document.activeElement);
    win.remove();
    this.#next();
    if (had) this.#enter(this.#all.find((w) => w.classList.contains('focus')));
  }

  // the stops of the keyboard in a window: what can take the focus and is shown; an embedded frame is one stop
  #stops(win) {
    return [...win.querySelectorAll('a[href], button, input, select, textarea, summary, iframe, [tabindex]')]
      .filter((el) => !el.disabled && !(el.localName === 'input' && el.type === 'hidden') && el.tabIndex >= 0 && !el.closest('[inert]') && el.checkVisibility({ visibilityProperty: true, contentVisibilityAuto: true }));
  }

  // keyboard focus into a window (its first stop), with no window left into the main area of the desk or the first item of the dock
  #enter(win) {
    const to = (win ? this.#stops(win)[0] : null) ?? (win ? win.querySelector('.d-wbar') : null)
      ?? this.querySelector('.d-dock a.d-dk') ?? this.#work;
    if (!to) return;
    if (to.tabIndex < 0 && !to.hasAttribute('tabindex')) to.setAttribute('tabindex', '-1');
    to.focus({ preventScroll: true });
  }

  #toggleMax(win) {
    this.#setState(win, this.#state(win) === 'max' ? 'normal' : 'max');
    this.#focus(win);
  }

  // ---- the events ----

  #click = (e) => {
    const mine = e.target.closest?.('.d-wlist button[data-win]');
    if (mine) {
      const win = this.#windowsOf(this.#listFor)[Number(mine.dataset.win)];
      this.#closeList();
      if (win) this.#focus(win);
      return;
    }
    const zone = e.target.closest?.('.d-snaps button[data-zone]');
    if (zone) {
      const win = this.#pickFor?.closest('.d-work > .d-win');
      this.#closePicker();
      if (win) this.#snapTo(win, zone.dataset.zone);
      return;
    }
    const tb = e.target.closest?.('.d-dock a.d-dk[data-app]');
    if (tb && e.button === 0 && !e.metaKey && !e.ctrlKey && !e.shiftKey && !e.altKey && this.#taskbar(tb)) { e.preventDefault(); return; }
    const act = e.target.closest('[data-act]');
    const win = e.target.closest('.d-work > .d-win');
    if (act && win) {
      e.preventDefault();
      if (act.dataset.act === 'close') this.#close(win);
      else if (act.dataset.act === 'min') { this.#setState(win, 'min'); win.classList.remove('focus'); this.#next(); }
      else if (act.dataset.act === 'max') { this.#closePicker(); this.#toggleMax(win); }
      return;
    }
    // the icons on the wall (decision 506): one click selects, a double-click or Enter (a click without a count) opens; without this script an icon is a plain link
    const folder = e.target.closest('.d-icons button.tl.folder');
    if (folder && e.button === 0 && !e.metaKey && !e.ctrlKey && !e.shiftKey && !e.altKey) {
      // a folder: the same select and open as an app; its own click would toggle the panel, so the two clicks of a double-click would open and shut it
      e.preventDefault();
      this.querySelector('.d-icons .sel')?.classList.remove('sel');
      folder.classList.add('sel');
      const panel = document.getElementById(folder.getAttribute('popovertarget') ?? '');
      if (e.detail !== 1 && panel && !panel.matches(':popover-open')) panel.showPopover?.();
      return;
    }
    const icon = e.target.closest('.d-icons a.tl');
    if (!e.target.closest('.d-icons .tl')) this.querySelector('.d-icons .sel')?.classList.remove('sel');
    if (icon && e.button === 0 && !e.metaKey && !e.ctrlKey && !e.shiftKey && !e.altKey) {
      this.querySelector('.d-icons .sel')?.classList.remove('sel');
      icon.classList.add('sel');
      if (e.detail === 1) { e.preventDefault(); return; }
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
    // Tab goes round inside the active window: from its last stop to its first, Shift+Tab the other way
    if (e.key === 'Tab' && !e.altKey && !e.ctrlKey && !e.metaKey) {
      const inside = e.target.closest?.('.d-work > .d-win.focus');
      if (inside) {
        const stops = this.#stops(inside);
        const from = stops.indexOf(e.target);
        if (stops.length && ((!e.shiftKey && from === stops.length - 1) || (e.shiftKey && from === 0))) {
          e.preventDefault();
          stops[e.shiftKey ? stops.length - 1 : 0].focus();
          return;
        }
      }
    }
    const bar = e.target.closest?.('.d-wbar');
    const win = bar?.closest('.d-win');
    if (!win) return;
    if (e.altKey && e.shiftKey && ['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown'].includes(e.key)) {
      e.preventDefault();
      const state = this.#state(win);
      const next = this.#step(state, e.key);
      if (next === 'min') { this.#setState(win, 'min'); win.classList.remove('focus'); this.#next(); return; }
      this.#setState(win, next);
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

  // the place Alt+Shift+an arrow leads to, like Win+arrow: a half with Left/Right (back to normal from the other side), Up and Down from a half make a quarter, from a quarter they go to the other row; Up from the top fills, Down from the bottom restores
  #step(state, key) {
    const halves = { left: ['tl', 'bl'], right: ['tr', 'br'] };
    if (key === 'ArrowLeft') return state === 'right' ? 'normal' : state === 'tr' ? 'tl' : state === 'br' ? 'bl' : state === 'tl' || state === 'bl' ? state : 'left';
    if (key === 'ArrowRight') return state === 'left' ? 'normal' : state === 'tl' ? 'tr' : state === 'bl' ? 'br' : state === 'tr' || state === 'br' ? state : 'right';
    if (key === 'ArrowUp') return state in halves ? halves[state][0] : state === 'bl' ? 'left' : state === 'br' ? 'right' : 'max';
    if (state in halves) return halves[state][1];
    if (state === 'tl') return 'left';
    if (state === 'tr') return 'right';
    return state === 'normal' ? 'min' : 'normal';
  }

  // ---- moving and resizing ----

  #show(kind) {
    if (!this.#hint) {
      this.#hint = document.createElement('div');
      this.#hint.className = 'd-snap';
      this.#work.append(this.#hint);
    }
    this.#hint.className = 'd-snap' + (kind ? ' ' + kind : '');
  }

  // the place a pointer at (px, py) of the work area snaps a dragged window to: a corner a quarter, a side a half, the top fills; null in the middle
  #zoneAt(px, py, rect) {
    const l = px <= EDGE, r = px >= rect.width - EDGE, t = py <= EDGE, b = py >= rect.height - EDGE;
    const cl = px <= CORNER, cr = px >= rect.width - CORNER, ct = py <= CORNER, cb = py >= rect.height - CORNER;
    if ((l && ct) || (t && cl)) return 'tl';
    if ((r && ct) || (t && cr)) return 'tr';
    if ((l && cb) || (b && cl)) return 'bl';
    if ((r && cb) || (b && cr)) return 'br';
    return l ? 'left' : r ? 'right' : t ? 'max' : null;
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
    let frame = 0;                // the requestAnimationFrame of the pending write: the pointer may move many times a frame, the window is written once
    let want = null;              // what the next frame writes: a shift in px (move) or a place (resize)
    let shift = { x: 0, y: 0 };

    // move: the window is shifted by the compositor (translate), nothing is laid out again; resize changes the box, so it is written once a frame
    const paint = () => {
      frame = 0;
      if (!want) return;
      if (mode === 'move') win.style.translate = `${want.x}px ${want.y}px`;
      else this.#place(win, want);
      want = null;
    };
    const later = () => { if (!frame) frame = requestAnimationFrame(paint); };

    const move = (m) => {
      if (!started) {
        if (Math.hypot(m.clientX - from.x, m.clientY - from.y) < SLOP) return;
        started = true;
        this.classList.add('dragging');
        win.classList.add('moving');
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
        const x = clamp(base.x + dx, 0, 1 - base.w), y = clamp(base.y + dy, 0, 1 - base.h);
        shift = { x: (x - base.x) * rect.width, y: (y - base.y) * rect.height };
        want = shift;
        later();
        snap = this.#zoneAt(m.clientX - rect.left, m.clientY - rect.top, rect);
        this.#show(snap);
        return;
      }
      let { x, y, w, h } = base;
      if (edge.includes('e')) w = clamp(base.w + dx, minW, 1 - base.x);
      if (edge.includes('s')) h = clamp(base.h + dy, minH, 1 - base.y);
      if (edge.includes('w')) { x = clamp(base.x + dx, 0, base.x + base.w - minW); w = base.x + base.w - x; }
      if (edge.includes('n')) { y = clamp(base.y + dy, 0, base.y + base.h - minH); h = base.y + base.h - y; }
      want = { x, y, w, h };
      later();
    };

    const end = (cancelled) => {
      removeEventListener('pointermove', move);
      removeEventListener('pointerup', up);
      removeEventListener('pointercancel', cancel);
      removeEventListener('keydown', esc, true);
      if (frame) cancelAnimationFrame(frame);
      frame = 0;
      this.classList.remove('dragging');
      this.#show(null);
      this.#drag = null;
      if (!started) { win.classList.remove('moving'); return; }
      // written back: the shift becomes the place of the window (a cancelled move goes back to where it was); a snap is set one frame later, so it glides from where the window was dropped
      if (cancelled) { win.style.translate = ''; this.#setState(win, was); this.#place(win, this.#geomOf(base)); win.classList.remove('moving'); }
      else if (mode === 'move') {
        const g = { ...base, x: clamp(base.x + shift.x / rect.width, 0, 1 - base.w), y: clamp(base.y + shift.y / rect.height, 0, 1 - base.h) };
        win.style.translate = '';
        this.#place(win, g);
        const to = snap;
        requestAnimationFrame(() => { win.classList.remove('moving'); if (to) { this.#setState(win, to); this.#sync(true); } });
      } else { if (want) this.#place(win, want); win.classList.remove('moving'); }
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
