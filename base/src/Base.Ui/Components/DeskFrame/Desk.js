// <b-desk class="d-desk" data-save="/api/desk">: the windows of the desktop (decision 390, SHELL-03). The server writes the desk and its windows where this device left them and every program as a link; this adds what a link
// cannot do: a program the host lists (a link with data-frame) opens in a window of the desk, a window moves by its title bar, resizes from its edges and corners, snaps like Windows 11 (drag to the left or right edge: a half; to a corner: a quarter; to the top: fills the work area; rest the pointer on the maximise button and the small picker of layouts shows halves,
// thirds and quarters; Alt+Shift+arrows step through the same places), goes to the taskbar (minimise), fills the work area (maximise, double click on the title bar) and closes; the taskbar (decision 500, D1) shows one icon per app with a dot when it has a window and a short bar when it is in front; a click on
// the icon of an app with one window brings it to the front or minimises it, with several windows it lists them above the icon (hover shows the list too); the layout is kept per device (POST /api/desk, debounced). Without this script
// nothing is lost: the links open in their own tab (PAGE-01). Windows are made by cloning the server's template and set with createElement and textContent, never from markup (SEC-05); places are set through the style object, which the
// policy allows (SEC-02). At most MAX windows (on a phone at most PHONE_MAX: the oldest leaves the recents like on Android). The switcher (Switch.js, decision 395) shows the windows as thumbnails and cards by classes of this element and
// calls the few public methods below. An app in a window may ask for another window of its own origin or set its title (decision 501, D3) through ONE message listener that takes a message only from that window's own frame and exact origin
// (DeskOpenFilter.js) and draws text only; a frame that moves in the document is loaded again, so no window is ever moved out of the work area.
import { deskAs } from './DeskAs.js';
import './NewVersion.js';      // the desk stays open for days: like every page notices a new version of the server (decision 1146)
import { PHONE } from './PhoneShell.js';
import { acceptOpen, acceptAsk, acceptAt, acceptBack, allowOf, appFor, placeAllowed } from './DeskOpenFilter.js';
import { frontCookie } from './DeskFront.js';
import { FrameKeys } from './FrameKeys.js';
import { programBar } from './ProgramBar.js';
import { FrameSessions } from './FrameSessions.js';
import { frameName, pageStep } from './PhoneBack.js';
import { dragGesture } from './Drag.js';
import { frontOf, groupEntries, strokes, resolve, closeTarget, startPlace, keptPlace, keepPlace, keyState, keyMenu, mergeOrder, dropIndex, menuTab, longestPlace } from './DeskModel.js';
import { DeskGroupsView } from './DeskGroupsView.js';
import { sortRow } from './DeskSort.js';
import { ZONES, zoneAt, snapStep } from './DeskLayouts.js';
import { resolveBindings, matchBinding, isTextTarget } from './DeskKeys.js';

const MAX = 20;
const PHONE_MAX = 6;            // the programs a phone keeps alive at once
const SWITCHING = ['sw-over', 'sw-cards'];     // the modes in which a window is a thumbnail or a card: it is not moved, resized or snapped
const SLOP = 4;                 // px a press must move before it is a drag
const STEP = 0.05;              // the keys move and resize in steps of 5 % of the work area
const SAVE_AFTER = 600;         // ms after the last change
const Z0 = 5;                   // the lowest z-index of a window; the taskbar stands at 20
const Z1 = 19;
const SANDBOX = 'allow-scripts allow-same-origin allow-forms allow-popups allow-popups-to-escape-sandbox allow-downloads allow-modals';
const EDGES = ['n', 's', 'e', 'w', 'ne', 'nw', 'se', 'sw'];
const STATES = ['min', 'max', ...ZONES];
const ORDER = 'base.desk.taskbar';   // the order of the taskbar's keys, kept in this browser: { keys: [app ids and "g:<session>"], remote: { session: [ids of its windows] } }
const PICK_AFTER = 400;         // ms the pointer rests on the maximise button before the layouts show

// the name of a piece of the bar in the person's order: an app's id, or "g:<session>" of a remote group
const barName = (n) => (n.matches('.d-gr') ? n.dataset.name ?? '' : n.querySelector('a.d-dk')?.dataset.app ?? '');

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

// the name of an app's link: its label, else the words beside its icon (an app without a picture has a letter in the icon, which is not part of the name)
const nameOf = (link) => {
  const label = link.getAttribute('aria-label');
  if (label) return label;
  const c = link.cloneNode(true);
  for (const n of c.querySelectorAll('.ico, .d-strokes, [aria-hidden="true"]')) n.remove();
  return c.textContent.trim().replace(/\s+/g, ' ');
};

// case and accents folded, as the server's app search does (AppSearch.Fold)
const fold = (s) => s.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase().trim();

const clamp = (v, lo, hi) => Math.min(Math.max(v, lo), Math.max(lo, hi));
const pct = (v) => (Math.round(v * 1000) / 10) + '%';
const round3 = (v) => Math.round(v * 1000) / 1000;
const KEEP = 120;               // px of a window that stay on the screen when it is pushed past an edge (the owner, 21 Dec: a window may go partly out, like on Windows); the title bar never leaves the top
const BAR = 44;

// the apps this device opened last, newest first (the start menu's row "Recently used"), kept in this browser
const RECENT = 'base.desk.recent', RECENT_MAX = 6;
// the arrow of a title bar (decision 1065): every framed window keeps its room from the start, only an app known to stay silent has none (SILENT, their ids); how long a page may be silent after its load before the grey arrow goes,
// and how old a page's word may be at a load to be the new page's. ARROWS is the list of before, dropped.
const ARROW_AT = 'base.desk.arrow-at', SILENT = 'base.desk.silent', ARROWS = 'base.desk.arrows', BACK_WAIT = 600, BACK_FRESH = 5000;
function recentApps() {
  try { const v = JSON.parse(localStorage.getItem(RECENT) ?? '[]'); return Array.isArray(v) ? v.filter((x) => typeof x === 'string').slice(0, RECENT_MAX) : []; } catch { return []; }
}
// where the last closed window of each app was, and whether it was full or snapped, kept in this browser: another screen has other places (the owner, 29 Dec)
const CLOSED_AT = 'base.desk.closed-at';
function closedAt() { try { return JSON.parse(localStorage.getItem(CLOSED_AT) ?? '{}'); } catch { return {}; } }
function noteRecent(id) {
  if (!id) return;
  try { localStorage.setItem(RECENT, JSON.stringify([id, ...recentApps().filter((x) => x !== id)].slice(0, RECENT_MAX))); } catch { /* a browser that keeps nothing shows no row */ }
}

// the order the person gave the taskbar's keys (a list of names), and the order of the programs of each remote group
function savedOrder() {
  try {
    const v = JSON.parse(localStorage.getItem(ORDER) ?? 'null');
    const names = (a) => (Array.isArray(a) ? a.filter((x) => typeof x === 'string').slice(0, 60) : []);
    const remote = {};
    if (v?.remote && typeof v.remote === 'object') for (const [k, a] of Object.entries(v.remote).slice(0, 8)) remote[k.slice(0, 80)] = names(a);
    return { keys: names(v?.keys), remote };
  } catch { return { keys: [], remote: {} }; }
}

// the person's own keys, kept in this browser: { id: { code, mods } | null } (DeskKeys.js ignores any that belongs to the browser or the system)
function ownKeys() {
  try { const v = JSON.parse(localStorage.getItem('base.desk.keys') ?? 'null'); return v && typeof v === 'object' ? v : {}; } catch { return {}; }
}

class BDesk extends HTMLElement {
  #work = null;
  #hint = null;                 // the preview of a snap
  #timer = 0;
  #drag = null;
  #closedOwn = new Map();       // a closed own program window (data-own, decision 851): kept by app id so its tile opens it again with its content, never as an empty frame
  #places = '';                 // the id of the app whose own places open as windows (data-places, decision 502); '' when the desk has none
  #deskPath = '';               // the path of this desk: it never opens inside a window
  #picker = null;               // the picker of snap layouts (.d-snaps), shown under the maximise button of #pickFor
  #pickFor = null;
  #pickWin = null;              // the window the open picker is for
  #pickTimer = 0;
  #swallowUntil = 0;            // a click before this time is the release of a long press and is dropped
  #bindings = resolveBindings(ownKeys());      // the keys of the windows (DeskKeys.js): the defaults and the person's own
  #pop = null;                  // the list or menu over a key of the taskbar (.d-wlist)
  #popFor = null;               // what it shows: { kind: list | menu | group | catalog, item: the key, session? }
  #words = null;                // the taskbar's words and pictures (template#d-words, template#d-icons)
  #order = savedOrder().keys;   // the order of the bar's keys this person gave (a remote group is "g:<session>")
  #wid = 0;                     // the counter of the ids of this desk's windows in the taskbar's model
  #lastOpen = new WeakMap();    // window -> the time of its last request for a window (a flood of requests costs nothing more)
  #allKeys = new FrameKeys({ keyboard: navigator.keyboard, tell: (win, message) => this.#tell(win, message) });      // the keys of the program in front in full screen (base.desk.keys)
  #canBack = new WeakMap();    // window -> what its page last said: whether it has a way back (decision 1135)
  #backs = new WeakMap();      // window -> { said: when its page last spoke of going back, spoke: it ever did, timer: the grey arrow's last wait }
  #frames = new FrameSessions();      // the sessions programs told from their frames (base.desk.session), each bound to its window: only that frame is asked about it
  #groups = null;               // the remote groups of the taskbar (DeskGroupsView.js, decision 969)

  #watch = null;
  #inFront = null;              // the program in front of the phone, as last kept
  #saidFront = '';

  get #all() { return [...this.querySelectorAll('.d-work > .d-win')]; }

  connectedCallback() {
    this.#work = this.querySelector('.d-work');
    if (!this.#work) return;
    this.addEventListener('click', this.#click);
    this.addEventListener('dblclick', this.#dblclick);
    this.addEventListener('pointerdown', this.#pointerdown, true);
    this.addEventListener('contextmenu', this.#ctx, true);
    this.addEventListener('keydown', this.#key);
    this.addEventListener('keydown', this.#keyMenuKey, true);
    this.addEventListener('auxclick', this.#middle);
    this.addEventListener('mousedown', this.#noScroll);
    this.addEventListener('pointerover', this.#over);
    this.addEventListener('toggle', this.#toggled, true);
    this.addEventListener('input', this.#find);
    this.addEventListener('pointerout', this.#out);
    addEventListener('click', this.#outside, true);
    document.addEventListener('fullscreenchange', this.#fullscreenChange);
    addEventListener('pagehide', this.#leave);
    addEventListener('message', this.#message);
    document.addEventListener('click', this.#appLink);
    this.#watchLook();
    // a phone keeps few programs alive: what is over the cap (the oldest first, the order the server wrote) is let go, never the one in front
    if (matchMedia(PHONE).matches) for (const win of this.#all.filter((w) => !w.classList.contains('focus')).slice(0, Math.max(0, this.#all.length - PHONE_MAX))) win.remove();
    // the program in front is kept for the next load as soon as it changes (decision 1132): the classes are the switcher's (Switch.js), the page is what its frame says
    this.#watch = new MutationObserver(() => this.#keepFront());
    this.#watch.observe(this, { subtree: true, childList: true, attributes: true, attributeFilter: ['class', 'data-at'] });
    for (const win of this.#all) this.#adopt(win);
    this.#groups ??= new DeskGroupsView(this, this.#ports(), new Map(Object.entries(savedOrder().remote)));
    this.#picker = this.querySelector('.d-snaps');
    this.#places = this.dataset.places ?? '';
    this.#deskPath = this.dataset.deskPath ?? '';
    try { localStorage.removeItem(ARROWS); } catch { /* storage is off */ }
    const front = this.#all.find((w) => w.classList.contains('focus')) ?? this.#all.filter((w) => this.#state(w) !== 'min').at(-1);
    if (front) this.#focus(front, false);
    const bar = this.querySelector('.d-keys');
    bar?.addEventListener('scroll', () => this.#mask(bar), { passive: true });
    bar?.addEventListener('wheel', (e) => this.#wheel(e, bar), { passive: false });
    addEventListener('resize', this.#resized);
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
    this.removeEventListener('contextmenu', this.#ctx, true);
    this.removeEventListener('keydown', this.#key);
    this.removeEventListener('keydown', this.#keyMenuKey, true);
    this.removeEventListener('auxclick', this.#middle);
    this.removeEventListener('mousedown', this.#noScroll);
    this.removeEventListener('pointerover', this.#over);
    this.removeEventListener('toggle', this.#toggled, true);
    this.removeEventListener('input', this.#find);
    this.removeEventListener('pointerout', this.#out);
    removeEventListener('click', this.#outside, true);
    document.removeEventListener('fullscreenchange', this.#fullscreenChange);
    removeEventListener('pagehide', this.#leave);
    removeEventListener('message', this.#message);
    document.removeEventListener('click', this.#appLink);
    this.#looks?.close();
    this.#allKeys.end();
    this.#watch?.disconnect();
    removeEventListener('resize', this.#resized);
    clearTimeout(this.#timer);
    clearTimeout(this.#pickTimer);
    document.removeEventListener('click', this.#placeClick);
  }

  // ---- the program in front, for the next load (decision 1132) ----

  #keepFront() {
    if (!matchMedia(PHONE).matches) return;
    const cls = this.classList;
    // the open apps: what was in front stays kept until its card is closed
    if ((cls.contains('sw-cards') || cls.contains('sw-over')) && this.#inFront?.isConnected) return;
    const win = cls.contains('sw-app') ? this.#all.find((w) => w.classList.contains('focus')) ?? null : null;
    if (win && win !== this.#inFront && this.#timer) { clearTimeout(this.#timer); this.#save(false); }      // the server must have the window when the page is asked for again
    this.#inFront = win;
    const cookie = frontCookie(win && { app: win.dataset.app, href: this.#kept(win.dataset.href ?? ''), at: win.dataset.at }, location.protocol === 'https:');
    if (cookie !== this.#saidFront) document.cookie = this.#saidFront = cookie;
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

  /** a link to a place of this server (its settings, its store): the place as a window; false: it is none, or the desk shows none as windows. The phone's shell opens it like a program, so its bars stay (Switch.js). */
  openPlace(link) { return !!this.#openPlace(link.getAttribute('href') ?? '', nameOf(link), this.#symbolOf(link)); }

  /** an icon of the wall was dropped on the taskbar at <x> (px of the window): its app is pinned there, between the keys it was dropped between (the order is kept and the pins are saved in that order), its key made from the icon <link>; false when it is pinned already or there is no bar. */
  pinAt(app, x, link) {
    const bar = this.querySelector('.d-keys');
    if (!bar || typeof app !== 'string' || !app || app.length > 64 || this.#pinnedApps().includes(app)) return false;
    const items = [...bar.querySelectorAll(':scope > b-context.d-item:not([hidden]), :scope > .d-gr')];
    const name = barName;
    const at = dropIndex(x, items.map((n) => n.getBoundingClientRect()));
    const names = items.map(name);
    const pins = this.#pinnedApps();
    const slot = names.slice(0, at).filter((n) => pins.includes(n)).length;
    names.splice(at, 0, app);
    this.#order = names;
    this.#saveOrder();
    // the key: the one of an open, unpinned app stays and is pinned now, else a new one from the icon that was dropped; the page is not written again, so no window loses what it shows
    let key = bar.querySelector(`.d-item > a.d-dk[data-app="${CSS.escape(app)}"]`);
    if (!key && link) { key = this.#extraKey({ app, link }); if (key) bar.prepend(key.closest('b-context.d-item') ?? key); }
    key?.removeAttribute('data-extra');
    this.#savePins([...pins.slice(0, slot), app, ...pins.slice(slot)]);
    this.#dock();
    return true;
  }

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
    if (state === 'min' && this.#state(win) !== 'min') win.dataset.was = this.#state(win);      // large or snapped: it comes back as it went
    else if (state !== 'min') delete win.dataset.was;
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
    if (win.hasAttribute('data-frame') && !win.hasAttribute('data-own')) {
      const button = win.querySelector(':scope > .d-wbar > .d-wback');
      if (button && (!this.#inBar || matchMedia(PHONE).matches || this.#silentApps().includes(win.dataset.app))) button.hidden = true;
      else this.#arrow(win, false);      // its room before the page speaks
    }
    if (!win.querySelector('.d-rs')) {
      for (const edge of EDGES) {
        const handle = document.createElement('span');
        handle.className = 'd-rs';
        handle.dataset.edge = edge;
        win.append(handle);
      }
    }
    this.#apartAt(win, win.querySelector('.d-wbar a.d-wopen')?.getAttribute('href'));
    this.#sizes.observe(win);
    if (this.#state(win) !== 'min') this.#live(win);
  }

  // a narrow window leaves the sign for a new tab out before its title is cut to nothing (decision 1051); the menu keeps the line
  #sizes = new ResizeObserver((all) => { for (const e of all) e.target.classList.toggle('d-narrow', e.contentRect.width < 340); });

  // the address for a tab of its own stands twice in a title bar, on the sign beside reload and on the menu's line (the menu's other links are the '#' ones the script answers): both are set here
  #apartAt(win, href) {
    if (!href) return;
    for (const a of win.querySelectorAll('.d-wbar a.d-wopen, .d-wbar a.menu-item:not([href^="#"])')) {
      a.setAttribute('href', apart(href));
      a.setAttribute('target', '_blank');
      a.setAttribute('rel', 'noopener noreferrer');
    }
  }

  // what the host lets the program of an app ask the browser for (data-asks, decision 966)
  #asks() { try { return JSON.parse(this.dataset.asks ?? '{}') ?? {}; } catch { return {}; } }

  // a program the host lists is shown in its window: an iframe with the address of the window (the policy of this page frames exactly the listed origins)
  #live(win) {
    const body = win.querySelector('.d-wbody');
    const href = win.dataset.href ?? '';
    if (!body || !win.hasAttribute('data-frame') || win.hasAttribute('data-own') || body.querySelector('iframe') || !web(href)) return;
    const frame = document.createElement('iframe');
    frame.src = deskAs(win.dataset.at ?? href);      // a phone that came back: the page it showed (decision 1132, the server checked its origin)
    frame.name = frameName(matchMedia(PHONE).matches);      // the phone shell's frames say so (PhoneBack.js): no second window there
    frame.title = win.getAttribute('aria-label') ?? '';
    frame.setAttribute('sandbox', SANDBOX);
    frame.allow = allowOf(this.#asks()[win.dataset.app]);
    frame.referrerPolicy = 'no-referrer';
    body.replaceChildren(frame);
    win.classList.add('live');
    // a page that loaded wants nothing until it says so (dock.js says it again after its load)
    frame.addEventListener('load', () => {
      this.#allKeys.forget(win); this.#holdKeys(); this.#follow(win, frame); this.#backLoaded(win);
      // decision 996: a desk without zoom asks every program it frames for the same (a pinch in a frame would zoom the whole desk); dock.js of the program checks the sender
      if (document.documentElement.classList.contains('app-touch')) this.#tell(win, { t: 'base.desk.nozoom' });
      // a page that loaded right after a change may be older than the change: it looks too
      if (Date.now() - this.#lookAt < 60000) this.#tell(win, { t: 'base.desk.look' });
    });
  }

  #read = new WeakMap();      // per window the title read from its page, unlike one the app said itself (baseDesk.title)

  // the title of a window follows the title of the page it shows (decision 508): read on every load and when the page's <title> changes; a frame of another origin cannot be read and keeps what baseDesk.title says
  #follow(win, frame) {
    let doc = null;
    try { doc = frame.contentDocument; } catch { /* another origin */ }
    if (!doc) {
      // the title of a page of our own on the way there (the short sign-in page) is not the app's: the window has its name again
      if (win.dataset.title && win.dataset.title === this.#read.get(win)) this.#retitle(win, '');
      this.#read.delete(win);
      return;
    }
    const read = () => { const t = (doc.title ?? '').trim(); if (!t) return; this.#read.set(win, t); if (t !== win.dataset.title) this.#retitle(win, t); };
    read();
    const node = doc.querySelector('title');
    if (node) new MutationObserver(read).observe(node, { childList: true, characterData: true, subtree: true });
  }

  // ---- order and focus ----

  #focus(win, save = true) {
    this.#groups.said = '';
    if (this.#state(win) === 'min') this.#setState(win, win.dataset.was ?? 'normal');
    const others = this.#all.filter((w) => w !== win).sort((a, b) => (parseInt(a.style.zIndex, 10) || Z0) - (parseInt(b.style.zIndex, 10) || Z0));
    for (const w of others) if (w.classList.contains('focus') && w.querySelector(':scope > .d-wbar > .d-wtools[data-program]')) this.#tell(w, { t: 'base.desk.blur' });      // its menus under the title bar close
    others.forEach((w, i) => { w.classList.remove('focus'); w.style.zIndex = String(Math.min(Z0 + i, Z1 - 1)); });
    win.classList.add('focus');
    win.style.zIndex = String(Math.min(Z0 + others.length, Z1));
    this.#sync(save);
    this.#typeInto(win);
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
    this.#holdKeys();
    if (save) {
      clearTimeout(this.#timer);
      this.#timer = setTimeout(() => this.#save(false), SAVE_AFTER);
    }
  }

  // the title of a window: what the app set (decision 501), else the name of the app
  #titleOf(win) { return win.dataset.title || win.getAttribute('aria-label') || ''; }

  // ---- the taskbar (decisions 500, 817, 819; the owner's reference of 22 Dec) ----
  //
  // One key per app. What the keys show is computed by DeskModel.js from the entries of #entries(); this draws it. The sessions of other machines are told by a program in its window (base.desk.session) or by the host (setSession);
  // each is a group of its own beside the keys (DeskGroups.js, DeskGroupsView.js, decision 969) and every action on one goes out to that program or as an event to the host (they act, never this script): a menu is bound to the
  // session and the window id of its row and looked up again when a row is used, so a session that changed in between never receives the action of an old row.
  // A click on a key brings its window forward, minimises it when it is in front, or lists the windows when there are several (the windows only: the app's name, a row each, no X); a right click or a long press opens the menu over the key
  // (the windows with their X, open or new window, pin or unpin). Nothing opens by hovering. The keys are sorted by dragging (DeskSort.js); when the bar is full the groups fold, and what still does not fit scrolls sideways.

  /** the id of a window of this desk inside the taskbar's model (a counter; never shown) */
  #idOf(win) { return win.dataset.wid ?? (win.dataset.wid = 'w' + (++this.#wid)); }

  // the app a window belongs to in the taskbar: a window of an own place (the settings, the store) belongs to the tile whose path it shows (the longest that fits), so each place has its own key and is pinned by its own id; no tile: the desk's app
  #appOf(win) { return this.#placeTile(win)?.dataset.app ?? win.dataset.app ?? ''; }

  #placeTile(win) {
    if (!this.#places || win.dataset.app !== this.#places) return null;
    const fits = [...document.querySelectorAll('.d-wall a.tl[data-app], .launcher a.tl[data-app], .d-start a.tl[data-app]')].filter((a) => !a.hasAttribute('data-frame') && this.#shows(a, win));
    return fits.sort((a, b) => b.pathname.length - a.pathname.length)[0] ?? null;
  }

  /** every window of this desk the taskbar knows */
  #entries() {
    const frontWin = this.#focused();
    return this.#all.map((win) => ({ session: '', id: this.#idOf(win), app: this.#appOf(win), title: this.#titleOf(win), min: this.#state(win) === 'min', front: win === frontWin, win }));
  }

  #focused() { return this.#all.find((w) => w.classList.contains('focus') && this.#state(w) !== 'min') ?? null; }

  /**
   * A session of another machine, told by the host: <list> = [{ id, app, title, min }] for the session <id> named <name>. An empty list is a session without windows (its group shows the mark alone); no list at all ends it.
   * <info> is optional: { programs: [{ app, name, icon }], path, mark: { colour, label, kind } } (the same rules as base.desk.session); what a later telling leaves out stays. The front window is set by activateRemote.
   */
  setSession(id, name, list, info) {
    if (typeof id !== 'string' || !id) return;
    this.#groups?.sessions.set(id, name, list, info);
    this.#dock();
  }

  /** the host says a remote window is now the one in front (and so no window of this desk is) */
  activateRemote(session, id) {
    if (!this.#groups?.sessions.activate(session, id)) return;
    this.#groups.said = session;
    for (const w of this.#all) w.classList.remove('focus');
    this.#dock();
  }

  // the host acts on a remote window or program: the desk only says what the person asked (action activate, minimise, close, launch with an app, pin with an app and on, order with the apps, end), with the session and the window id of the row it was asked at
  #askRemote(action, ref, more = {}) {
    // a session a program told from its frame: the ask goes to exactly that frame, with the id the program gave (never to the host, never to another frame); a window that is gone gets nothing
    if (this.#frames.has(ref.session)) {
      const told = this.#frames.route(ref.session, (w) => this.#all.includes(w));
      if (!told) return;
      if (action === 'end' && this.#frames.keys(told.win).length < 2) { this.#close(told.win); return; }      // the window's only session is the window: closing it ends it
      if (['activate', 'launch', 'again', 'cad'].includes(action) && !(told.win.classList.contains('focus') && this.#state(told.win) !== 'min')) this.#focus(told.win);      // the program's window comes to the front of the desk, then the program brings its own window forward
      this.#tell(told.win, { t: 'base.desk.remote', action, session: told.id, ...(typeof ref.id === 'string' && ref.id ? { id: ref.id } : {}), ...more });
      return;
    }
    this.dispatchEvent(new CustomEvent('desk-remote', { bubbles: true, detail: { action, session: ref.session, id: ref.id ?? '', ...more } }));
  }

  // the name and the picture of the same app on this desk (a key of its own in the bar), for a program of a remote group
  #ownKey(app) { return this.querySelector(`.d-keys .d-item > a.d-dk[data-app="${CSS.escape(app)}"]`); }

  // the words and the small pictures the page wrote for the lists and menus (template#d-words, template#d-icons): the script makes none of its own
  #word(key, vars = {}) {
    if (!this.#words) {
      this.#words = {};
      for (const i of this.querySelector('template#d-words')?.content.querySelectorAll('[data-w]') ?? []) this.#words[i.dataset.w] = i.textContent;
    }
    let s = this.#words[key] ?? '';
    for (const [k, v] of Object.entries(vars)) s = s.replaceAll('{' + k + '}', v);
    return s;
  }

  #icon(name) {
    const i = this.querySelector('template#d-icons')?.content.querySelector(`[data-i="${name}"] > *`);
    return i ? i.cloneNode(true) : document.createComment('');
  }

  // the windows of a taskbar entry: those of its app id, and those that show the entry's own address (a window of an own place has the id of the desk's app, not of the pinned entry; same origin, and for this server the same path or one under it)
  #windowsOf(id) {
    const item = [...this.querySelectorAll('.d-keys a.d-dk[data-app]')].find((a) => a.dataset.app === id && !a.hasAttribute('data-extra'));
    return this.#all.filter((w) => this.#appOf(w) === id || (item && this.#shows(item, w)));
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

  // the entries a key stands for: the windows of this desk that belong to it; the Remote app's key only those without a session (they belong to their group)
  #entriesOf(item, entries) {
    const app = item.dataset.app;
    const wins = this.#windowsOf(app);
    return entries.filter((e) => wins.includes(e.win) && !(app === this.dataset.remoteApp && this.#grouped(e.win)));
  }

  // whether a window shows a session: one its frame told, or, for the Remote app, one the host told
  #grouped(win) { return this.#frames.keys(win).length > 0 || (win.dataset.app === this.dataset.remoteApp && !!this.#groups?.hosted().length); }

  // the strokes under a key: one accent stroke for each window of the active app, a short grey one for an app in the background; the count of notices is not here (a number on a key is for notices). The key says what it stands for to a screen reader: name, windows, pinned.
  #mark(item, list, front) {
    const { accent, grey } = strokes(list, front);
    if (list.length) item.setAttribute('data-running', ''); else item.removeAttribute('data-running');
    if (accent) item.setAttribute('data-focused', ''); else item.removeAttribute('data-focused');
    const sig = accent + (grey ? 'g' : '');
    let box = item.querySelector(':scope > .d-strokes');
    if (!box) { box = document.createElement('span'); box.className = 'd-strokes'; box.setAttribute('aria-hidden', 'true'); item.append(box); }
    if (box.dataset.sig !== sig) {
      box.dataset.sig = sig;
      box.replaceChildren(...Array.from({ length: accent || (grey ? 1 : 0) }, () => { const i = document.createElement('i'); if (accent) i.className = 'on'; return i; }));
    }
    item.dataset.name ??= item.getAttribute('aria-label') ?? '';
    const name = item.dataset.name;
    item.title = list.length === 1 ? list[0].title || name : name;
    const { state, count } = keyState(list, front);
    item.dataset.state = state;
    const status = count > 1 ? this.#word('many', { n: String(count) }) : state === 'idle' ? this.#word('start') : state === 'min' ? this.#word('min') : state === 'active' ? this.#word('active') : this.#word('open');
    item.setAttribute('aria-label', [name, status].join(' · '));
    item.setAttribute('aria-haspopup', 'menu');
  }

  #dock() {
    if (!this.#groups) return;
    const entries = this.#entries();
    const front = frontOf(entries);
    const room = this.querySelector('.d-keys .d-open');
    const bar = this.querySelector('.d-keys');
    const remoteApp = this.dataset.remoteApp ?? '';
    const groups = this.#groups.sessions.size + this.#groups.machines.length;      // beside them the Remote key always stands, also when it is not pinned
    const seen = new Set(), covered = new Set();
    for (const item of this.querySelectorAll('.d-keys > .d-item > a.d-dk[data-app], .d-keys > .d-open a.d-dk[data-app]')) {
      const extra = item.hasAttribute('data-extra');
      const remote = !!remoteApp && item.dataset.app === remoteApp;
      let list = this.#entriesOf(item, entries);
      if (extra) list = list.filter((e) => !covered.has(e.win));      // a window that a pinned entry shows gives no extra key
      if (extra && !list.length && !(remote && groups)) { item.closest('b-context.d-item')?.remove(); continue; }
      item.setAttribute('draggable', 'false');
      item.closest('b-context.d-item')?.classList.toggle('d-remote-key', remote);
      this.#mark(item, list, front);
      seen.add(item.dataset.app);
      if (!extra) for (const e of list) covered.add(e.win);
    }
    if (room) {
      const loose = entries.filter((e) => !covered.has(e.win) && !(e.app === remoteApp && this.#grouped(e.win)));
      const apps = [...groupEntries(loose)].map(([, list]) => list[0]);
      const tile = remoteApp && groups && !seen.has(remoteApp) && !apps.some((e) => e.app === remoteApp) && this.#tile(remoteApp);
      if (tile) apps.push({ app: remoteApp, link: tile });
      for (const first of apps) {
        if (seen.has(first.app)) continue;
        seen.add(first.app);
        const key = this.#extraKey(first);
        if (!key) continue;
        const holder = key.closest('b-context.d-item') ?? key;
        holder.classList.toggle('d-remote-key', first.app === remoteApp);
        room.append(holder);
        this.#mark(key, this.#entriesOf(key, entries), front);
      }
    }
    if (bar) this.#groups.draw(bar);
    this.#arrange();
    this.#refreshPop();
    this.#overflow();
  }

  // the tile of an app in the start menu or on the wall: its address, name and picture
  #tile(app) { return this.querySelector(`.d-start a.tl[data-app="${CSS.escape(app)}"], .d-icons a.tl[data-app="${CSS.escape(app)}"]`); }

  // what the groups may ask of the desk (DeskGroupsView.js)
  #ports() {
    return {
      word: (k, vars) => this.#word(k, vars), line: (...a) => this.#line(...a), sep: () => this.#sep(), title: (text) => this.#title(text),
      focused: () => this.#focused(), remoteApp: () => this.dataset.remoteApp ?? '\u0000',
      frameOf: (id) => this.#frames.has(id), sessionsIn: (win) => this.#frames.keys(win),
      winOf: (id) => (this.#frames.has(id) ? this.#frames.route(id, (w) => this.#all.includes(w))?.win : this.#all.find((w) => w.dataset.app === this.dataset.remoteApp)) ?? null,
      appOf: (id) => (this.#frames.has(id) ? this.#frames.route(id, () => true)?.win.dataset.app : this.dataset.remoteApp) ?? '',
      minimised: (win) => this.#state(win) === 'min', focus: (win) => this.#focus(win), minimise: (win) => this.#minimise(win),
      ask: (action, ref, more) => this.#askRemote(action, ref, more),
      appName: (app) => this.#ownKey(app)?.dataset.name || this.#ownKey(app)?.getAttribute('aria-label') || '',
      appIcon: (app) => this.#ownKey(app)?.querySelector('.ico')?.cloneNode(true) ?? this.#remoteIcon(),
      symbol: (name) => { const s = document.createElement('span'); s.className = 'ico themed'; s.setAttribute('aria-hidden', 'true'); s.append(this.#icon(name)); return s; },
      openMachine: (m) => this.#openMachine(m), openCatalog: (item, session) => this.#openPop('catalog', item, { session }), closePop: () => this.#closePop(), render: () => this.#dock(),
      save: (machines) => this.#post({ kind: 'machines', machines }),
    };
  }

  #minimise(win) { this.#setState(win, 'min'); win.classList.remove('focus'); this.#next(); }

  // a pinned machine: the address is the origin of the app's own tile and the path, never an address from the setting
  #openMachine(m) {
    const tile = this.#tile(m.app);
    if (!tile || typeof m.path !== 'string' || !m.path.startsWith('/') || m.path.startsWith('//')) return;
    let url;
    try { url = new URL(m.path, new URL(tile.getAttribute('href') ?? '', location.href).origin).href; } catch { return; }
    const have = this.#all.find((w) => w.dataset.app === m.app && absolute(w.dataset.href ?? '') === url);
    if (have) this.#focus(have);
    else if (!tile.hasAttribute('data-frame') || !this.#make(m.app, nameOf(tile), url, tile.querySelector('.ico'))) window.open(deskAs(url), '_blank', 'noopener');
  }

  // a press on the Remote key while every window of the app shows a session: a new window of it (false: the link does what it does)
  #openRemote(item) {
    const app = item.dataset.app;
    const tile = this.#tile(app) ?? item;
    const have = this.#windowsOf(app);
    if (!have.length || !tile.hasAttribute('data-frame') || have.some((w) => w.hasAttribute('data-own'))) return false;      // none yet: the link opens one; a program the host draws has one window
    return !!this.#make(app, nameOf(tile), absolute(tile.getAttribute('href') ?? ''), tile.querySelector('.ico'));
  }

  // an app that is open and not pinned: its key stands at the end of the pinned ones while a window is open (the key is the server's own template, K01: an empty key is never made). first = { app, win } or { app, link }
  #extraKey(first) {
    const template = this.querySelector('template#d-keytpl');
    if (!template) return null;
    const holder = document.importNode(template.content.firstElementChild, true);
    const a = holder.querySelector('a.d-dk');
    if (!a) return null;
    const tile = first.win ? this.#placeTile(first.win) : null;
    const name = tile ? nameOf(tile) : (first.win?.getAttribute('aria-label') ?? (first.link ? nameOf(first.link) : ''));
    a.href = first.win?.dataset.href ?? first.link?.getAttribute('href') ?? '';
    a.target = '_blank';
    a.rel = 'noopener noreferrer';
    a.setAttribute('aria-label', name);
    a.title = name;
    a.dataset.name = name;
    a.dataset.app = first.app;
    a.setAttribute('draggable', 'false');
    if (!first.link || first.link.hasAttribute('data-frame')) a.setAttribute('data-frame', '');
    a.setAttribute('data-extra', '');
    const icon = first.win?.querySelector('.d-wbar .ico') ?? first.link?.querySelector('.ico');
    const own = a.querySelector('.ico');
    if (icon) (own ? own.replaceWith(icon.cloneNode(true)) : a.prepend(icon.cloneNode(true)));
    else if (own) own.remove();
    // the menu lines that only an unpinned app has: open it, pin it (the id goes into the form)
    for (const part of holder.querySelectorAll('.menu > *')) if (part.matches('form') && part.elements.kind?.value === 'pin') part.elements.value.value = first.app;
    return a;
  }

  // the remote picture the host gave (data-remote-icon, a path of this server) over the monitor symbol, which stays under it while it loads
  #remoteIcon() {
    const shell = document.createElement('span');
    shell.className = 'ico themed';
    shell.setAttribute('aria-hidden', 'true');
    const svg = this.querySelector('.d-sw-btn svg');
    if (svg) shell.append(svg.cloneNode(true));
    const src = this.dataset.remoteIcon ?? '';
    if (/^\/(?!\\)[^\\]*$/.test(src) && !src.includes('..')) {
      const img = document.createElement('img');
      img.className = 'ico-img';
      img.alt = '';
      img.width = img.height = 128;
      img.src = src;
      shell.classList.add('has-img');
      shell.append(img);
    }
    return shell;
  }

  // ---- the order of the keys, and the bar that scrolls ----

  // the keys stand in the order the person gave (kept in this browser); a key that was never placed stays near where it came (DeskModel.mergeOrder). A remote group is one piece of this order; the pale marks stand after all.
  #arrange() {
    const bar = this.querySelector('.d-keys');
    if (!bar) return;
    const nodes = [...bar.querySelectorAll(':scope > b-context.d-item, :scope > .d-open > b-context.d-item, :scope > .d-gr')];
    const name = barName;
    const order = mergeOrder(nodes.map(name), this.#order);
    const sorted = order.map((k) => nodes.find((n) => name(n) === k)).filter(Boolean);
    const all = [...sorted, ...bar.querySelectorAll(':scope > .d-gpin')];
    const now = [...bar.children].filter((n) => all.includes(n));
    if (all.length === now.length && all.every((n, i) => n === now[i])) return;
    for (const n of all) bar.append(n);
  }

  #saveOrder() {
    try { localStorage.setItem(ORDER, JSON.stringify({ keys: this.#order, remote: Object.fromEntries(this.#groups.order) })); } catch { /* a browser that keeps nothing forgets the order */ }
  }

  #resized = () => { this.#closePop(); this.#overflow(); };

  // the bar scrolls sideways, the wheel turns it, a soft fade at an end says there is more; the active key is kept in view
  #wheel(e, bar) {
    if (bar.scrollWidth <= bar.clientWidth || Math.abs(e.deltaY) <= Math.abs(e.deltaX)) return;
    e.preventDefault();
    bar.scrollBy({ left: e.deltaY, behavior: 'smooth' });
  }

  #mask(bar) {
    const x = bar.scrollLeft, end = bar.scrollWidth - bar.clientWidth - x;
    bar.style.maskImage = 'linear-gradient(to right,' + (x > 2 ? 'transparent,black 24px' : 'black,black 24px') + ',' + (end > 2 ? 'black calc(100% - 24px),transparent' : 'black calc(100% - 24px),black') + ')';
  }

  #overflow() {
    const bar = this.querySelector('.d-keys');
    if (!bar) return;
    this.#groups?.fold(bar, matchMedia(PHONE).matches);
    this.#mask(bar);
    const key = bar.querySelector(':scope > .d-item > a.d-dk[data-focused]') ?? bar.querySelector(':scope > .d-gr.on');
    const sig = key ? key.dataset.app ?? key.dataset.sid : '';
    if (!key || bar.dataset.seen === sig) { bar.dataset.seen = sig; return; }
    bar.dataset.seen = sig;
    const b = bar.getBoundingClientRect(), k = key.getBoundingClientRect();
    if (k.left < b.left || k.right > b.right) bar.scrollLeft += k.left - b.left - (b.width - k.width) / 2;
  }

  // ---- the list above a key (a click) and the menu over it (a right click, a long press) ----

  // one row of a window list or a menu: the server's own row (template#d-rowtpl) with the title as text and the id of its window and session on it
  #row(e, front) {
    const template = this.querySelector('template#d-rowtpl');
    const row = template ? document.importNode(template.content.firstElementChild, true) : null;
    if (!row) return null;
    row.dataset.sid = e.session || '';
    row.dataset.wid = e.id;
    const current = e === front;
    row.classList.toggle('cur', current);
    row.classList.toggle('min', !!e.min);
    const title = row.querySelector('.wrow-t > span');
    if (title) title.textContent = e.title;
    const t = row.querySelector('.wrow-t');
    if (current) t.setAttribute('aria-current', 'true'); else t.removeAttribute('aria-current');
    const x = row.querySelector('.rx');
    if (x) x.setAttribute('aria-label', this.#word('closeNamed', { name: e.title }));
    return row;
  }

  // a row of the list a click opens: the picture (an app's icon, or, with the number of the session as `hue`, the small screen of a session; two looks alternate), the title, whether it is active, open or minimised, a tick for the active one
  #choice(picture, title, state, ref, cur, hue = null) {
    const template = this.querySelector('template#d-choicetpl');
    const b = template ? document.importNode(template.content.firstElementChild, true) : null;
    if (!b) return null;
    b.dataset.sid = ref.session;
    b.dataset.wid = ref.id;
    b.classList.toggle('cur', cur);
    const slot = b.querySelector('.wch-i');
    if (hue !== null) { slot.classList.add('screen'); slot.classList.toggle('alt', hue % 2 === 1); }
    slot.append(picture);
    b.querySelector('.wch-t > b').textContent = title;
    b.querySelector('.wch-s').textContent = state;
    return b;
  }

  // a line of a menu: an icon (or a picture) and a word; what it does is its data-act
  #line(act, icon, text, data = {}) {
    const template = this.querySelector('template#d-linetpl');
    const b = template ? document.importNode(template.content.firstElementChild, true) : null;
    if (!b) return null;
    b.dataset.act = act;
    for (const [k, v] of Object.entries(data)) b.dataset[k] = v;
    b.querySelector('.d-ml-i').append(typeof icon === 'string' ? this.#icon(icon) : icon);
    b.querySelector('.d-ml-t').textContent = text;
    return b;
  }

  #sep() { const s = document.createElement('hr'); s.className = 'd-pop-sep'; return s; }

  #title(text) { const t = document.createElement('div'); t.className = 'd-pop-t'; t.textContent = text; return t; }

  #head(picture, text) {
    const h = document.createElement('div');
    h.className = 'd-pop-h';
    const b = document.createElement('b');
    b.textContent = text;
    h.append(picture, b);
    return h;
  }

  #keyPicture(item) {
    const own = item.querySelector('.ico');
    return own ? own.cloneNode(true) : this.#remoteIcon();
  }

  #stateWord(e, front) { return e.min ? this.#word('min') : e === front ? this.#word('active') : this.#word('open'); }

  // what the list or menu of `pf` shows now, from what exists now; null when there is nothing to show any more (the list is gone)
  #popNodes(pf, entries, front) {
    const item = pf.item;
    if (pf.kind === 'group') return this.#groups.menu(item);
    if (pf.kind === 'catalog') return this.#groups.catalog(pf.session);
    const list = this.#entriesOf(item, entries);
    const name = item.dataset.name ?? '';
    if (pf.kind === 'list') {
      if (list.length < 2) return null;
      return [this.#title(name), ...list.map((e) => this.#choice(this.#keyPicture(item), e.title, this.#stateWord(e, front), { session: e.session, id: e.id }, e === front)).filter(Boolean)];
    }
    const plan = keyMenu(list, { name, pinned: !item.hasAttribute('data-extra'), front });
    const out = [this.#head(this.#keyPicture(item), name)];
    for (const l of plan) {
      if (l.type === 'mode') out.push(this.#line(l.mode === 'min' ? 'min' : 'activate', l.mode === 'min' ? 'minus' : 'restore', this.#word(l.mode === 'min' ? 'minimise' : l.mode === 'restore' ? 'restore' : 'front'), { sid: l.ref.session, wid: l.ref.id }));
      else if (l.type === 'close') out.push(this.#line('close', 'x', this.#word('closeWin'), { sid: l.ref.session, wid: l.ref.id }));
      else if (l.type === 'row') { const e = resolve(entries, l.ref); const row = e && this.#row(e, front); if (row) out.push(row); }
      else if (l.type === 'sep') out.push(this.#sep());
      else if (l.type === 'open') out.push(this.#line('open', 'square', this.#word('openApp')));
      else if (l.type === 'pin') out.push(this.#line('pin', l.on ? 'pin' : 'pin-off', this.#word(l.on ? 'pin' : 'unpin')));
    }
    return out;
  }

  #popToggle(kind, item, more = {}) {
    if (this.#popFor?.item === item && this.#popFor.kind === kind && this.#pop && !this.#pop.hidden) { this.#closePop(); return; }
    this.#openPop(kind, item, more);
  }

  #openPop(kind, item, more = {}) {
    this.#closePicker();
    this.#popFor = { kind, item, ...more };
    this.#refreshPop(true);
  }

  // the list or menu follows what exists: a window came or went while it is open, the rows are drawn again; it is gone when nothing is left to show (a stale row is dropped with it)
  #refreshPop(place = false) {
    const pf = this.#popFor;
    if (!pf || (!place && (!this.#pop || this.#pop.hidden))) return;
    const entries = this.#entries();
    const nodes = pf.item.isConnected ? this.#popNodes(pf, entries, frontOf(entries)) : null;
    if (!nodes?.length) { this.#closePop(); return; }
    if (!this.#pop) {
      this.#pop = document.createElement('div');
      this.#pop.className = 'd-wlist';
      this.#pop.setAttribute('role', 'menu');
      this.#pop.tabIndex = -1;
      this.#pop.addEventListener('click', this.#popClick);
      this.append(this.#pop);
    }
    const focused = this.#pop.contains(document.activeElement);
    this.#pop.dataset.kind = pf.kind === 'list' ? 'list' : 'menu';
    this.#pop.setAttribute('aria-label', pf.item.dataset.name || this.#word('remote'));
    this.#pop.hidden = false;
    this.#pop.replaceChildren(...nodes);
    if (place) {
      const desk = this.getBoundingClientRect();
      const at = pf.item.getBoundingClientRect();
      const w = this.#pop.offsetWidth;
      this.#pop.style.left = Math.round(clamp(at.left - desk.left + at.width / 2 - w / 2, 8, desk.width - w - 8)) + 'px';
    }
    if (focused || (place && pf.kbd)) this.#pop.querySelector('button')?.focus({ preventScroll: true });      // a person at the keyboard lands on the first row; a pointer leaves the focus where the key's menu can still be closed by Escape
    else if (place) this.#pop.focus({ preventScroll: true });
  }

  #closePop() {
    if (this.#pop) this.#pop.hidden = true;
    this.#popFor = null;
  }

  // a click on the key of an app that has windows: one window comes to the front, or goes to the taskbar when it is in front already; several: their list. False: the app has no window, the link opens one.
  #taskbar(item, kbd = false) {
    const list = this.#entriesOf(item, this.#entries());
    if (!list.length) return item.dataset.app === this.dataset.remoteApp && this.#openRemote(item);
    if (list.length === 1) {
      const e = list[0];
      this.#closePop();
      if (e.front) this.#minimise(e.win); else this.#focus(e.win);
      return true;
    }
    this.#popToggle('list', item, { kbd });
    return true;
  }

  // the host starts a program of a session (only while the session is there)
  #launch(session, app) {
    this.#closePop();
    if (!this.#groups.sessions.has(session) || !app) return;
    this.#askRemote('launch', { session, id: '' }, { app });
  }

  // the menu of a key or of a part of a remote group: a right click, a long press, the menu key
  #keyMenu(key, kbd = false) {
    this.#popToggle(key.classList.contains('d-gk') ? 'group' : 'menu', key, { kbd });
  }

  // pin or unpin the app of a key: the key keeps its place and the server keeps the pins in the order of the bar
  #pin(item, on) {
    const key = item.closest('b-context.d-item');
    if (on) item.removeAttribute('data-extra');
    else if (this.#entriesOf(item, this.#entries()).length || (item.dataset.app === this.dataset.remoteApp && this.#groups.sessions.size)) item.setAttribute('data-extra', '');
    else key?.remove();
    this.#savePins();
    this.#dock();
  }

  // the apps the bar has pinned, in the order of the bar
  #pinnedApps() {
    return [...this.querySelectorAll('.d-keys > b-context.d-item > a.d-dk[data-app]:not([data-extra])')].map((a) => a.dataset.app);
  }

  #savePins(apps = this.#pinnedApps()) { this.#post({ kind: 'pins', apps }); }

  #post(change) {
    const url = this.dataset.save;
    if (url) fetch(url, { method: 'POST', credentials: 'same-origin', headers: { 'Content-Type': 'application/json', 'X-Base': '1' }, body: JSON.stringify(change) }).catch(() => {});
  }

  // a row or line of the list or menu was used: the row is looked up again here, so one whose session or window is gone does nothing (the rows are then drawn again from what exists now); the X closes ONLY the window it names, not switching to it first
  #popClick = (e) => {
    const btn = e.target.closest?.('[data-act]');
    if (!btn || !this.#pop?.contains(btn)) return;
    e.preventDefault();
    e.stopPropagation();
    const holder = btn.closest('.wrow') ?? btn;
    const act = btn.dataset.act;
    const sid = holder.dataset.sid ?? '', wid = holder.dataset.wid ?? '';
    const pf = this.#popFor;
    if (!pf) return;
    if (act.startsWith('g-')) { this.#groups.act(act, btn.dataset, pf.item); return; }
    if (act === 'launch') { this.#launch(btn.dataset.sid ?? '', btn.dataset.app ?? ''); return; }
    if (act === 'pin') { const item = pf.item; const on = item.hasAttribute('data-extra'); this.#closePop(); this.#pin(item, on); return; }
    if (act === 'open') { const item = pf.item; this.#closePop(); if (!(item.dataset.app === this.dataset.remoteApp && this.#openRemote(item)) && !this.#open(item)) window.open(deskAs(item.href), '_blank', 'noopener'); return; }
    const entries = this.#entries();
    const ref = { session: sid, id: wid };
    const target = act === 'close' ? closeTarget(entries, ref) : resolve(entries, ref);
    if (!target) { this.#dock(); return; }      // stale: the rows are drawn again from what exists now
    const w = resolve(entries, ref);
    if (act === 'close') { this.#close(w.win); return; }
    this.#closePop();
    if (act === 'min') this.#minimise(w.win); else this.#focus(w.win);
  };

  // a key of the taskbar was pressed: dragging it sorts (a mouse after a few pixels, a finger after a long press); a finger that lets go after the long press without moving gets the menu. A group moves as one piece by its
  // mark, its programs are sorted inside it; a pale mark stays where it is
  #keyDown(e, key) {
    if (this.#switching) return;
    if (e.pointerType !== 'mouse') e.stopPropagation();      // the long press is the sorting's, and its release the menu's (the menu host's own long press is not used here)
    const program = key.classList.contains('d-gprog');
    const item = program || key.classList.contains('d-gpin') ? key : key.closest(key.classList.contains('d-gk') ? '.d-gr' : 'b-context.d-item');
    const bar = program ? key.closest('.d-gps') : this.querySelector('.d-keys');
    if (!item || !bar) return;
    const session = key.dataset.sid;
    sortRow(e, {
      item, bar, desk: this, room: program ? null : bar.closest('.d-dock'),
      items: () => (program ? [...bar.children] : key.classList.contains('d-gpin') ? [item] : [...bar.querySelectorAll(':scope > b-context.d-item, :scope > .d-gr')].filter((n) => n.checkVisibility())),
      name: program ? (n) => n.dataset.wid : barName,
      onStart: () => this.#closePop(),
      onTap: () => this.#keyMenu(key),
      onDrop: (names) => {
        if (program) this.#groups.sorted(session, names); else this.#order = names;
        this.#saveOrder();
        this.#dock();
        if (!program) this.#savePins();
      },
    });
  }

  // the middle button closes a program of a group, or the session of its mark
  #middle = (e) => {
    const b = e.button === 1 ? e.target.closest?.('.d-keys .d-gk') : null;
    if (b) { e.preventDefault(); this.#groups.middle(b); }
  };

  #noScroll = (e) => { if (e.button === 1 && e.target.closest?.('.d-keys .d-gk')) e.preventDefault(); };      // no autoscroll of the bar under the middle button

  // hovering opens nothing on the taskbar (the owner, 22 Dec); only the layouts under the maximise button show while the pointer rests there
  #over = (e) => {
    if (e.pointerType === 'touch') return;
    const max = e.target.closest?.('.d-wc[data-act="max"]');
    if (max) { if (!this.#switching && this.#picker) this.#pickLater(max); return; }
    if (e.target.closest?.('.d-snaps')) clearTimeout(this.#pickTimer);
  };

  #out = (e) => {
    if (e.pointerType === 'touch') return;
    if (e.target.closest?.('.d-wc[data-act="max"], .d-snaps')) {
      clearTimeout(this.#pickTimer);
      if (!e.relatedTarget?.closest?.('.d-wc[data-act="max"], .d-snaps')) this.#pickTimer = setTimeout(() => this.#closePicker(), 280);
    }
  };

  // ---- the start panel (K09) ----

  // the search field has the focus as soon as the panel opens, and what was typed before is gone when it closes
  #toggled = (e) => {
    const panel = e.target;
    if (!(panel instanceof HTMLElement) || panel.id !== 'd-start') return;
    if (e.newState === 'open') this.#fillRecent(panel);
    const input = panel.querySelector('.grid-search input[name="q"]');
    if (!input) return;
    if (e.newState === 'open') input.focus();
    else if (input.value) { input.value = ''; this.#found(panel, ''); }
  };

  // the row of the apps opened last: copies of the grid's own tiles (never markup from text, SEC-05); hidden while none is known
  #fillRecent(panel) {
    const box = panel.querySelector('.d-recent');
    const row = box?.querySelector('.d-recent-tiles');
    if (!box || !row) return;
    const tiles = recentApps().map((id) => panel.querySelector(`.grid a.tl[data-app="${CSS.escape(id)}"]`)).filter(Boolean).map((a) => { const c = a.cloneNode(true); c.removeAttribute('id'); return c; });
    row.replaceChildren(...tiles);
    box.hidden = tiles.length === 0;
  }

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

  // ---- the picker of snap layouts: six layouts, shown by hover, right-click, long press, the keyboard or the window menu (decision 820) ----

  // the pointer rests on the maximise button of a window: after a moment the layouts show under it; the zones are plain buttons the server wrote (every word is its)
  #pickLater(button) {
    clearTimeout(this.#pickTimer);
    if (this.#pickFor === button && !this.#picker.hidden) return;
    this.#pickTimer = setTimeout(() => {
      const win = button.closest('.d-work > .d-win');
      if (!win || this.#drag || this.#switching || !button.isConnected) return;
      this.#pickFor = button;
      this.#openPicker(win, button.getBoundingClientRect(), 'below', false);
    }, PICK_AFTER);
  }

  // the picker for <win> at <at> (a rectangle: the maximise button, a key of the taskbar, the title bar); <side> says where it opens; <focus>: the keyboard goes into it (arrows move between the zones, Enter snaps, Escape closes)
  #openPicker(win, at, side = 'below', focus = true) {
    if (!this.#picker || this.#switching) return;
    clearTimeout(this.#pickTimer);
    this.#pickWin = win;
    const desk = this.getBoundingClientRect();
    this.#picker.hidden = false;
    const w = this.#picker.offsetWidth, h = this.#picker.offsetHeight;
    this.#picker.style.left = Math.round(clamp(at.left - desk.left + at.width / 2 - w / 2, 8, desk.width - w - 8)) + 'px';
    this.#picker.style.top = Math.round(side === 'above' ? Math.max(8, at.top - desk.top - h - 8) : Math.min(at.bottom - desk.top + 6, desk.height - h - 8)) + 'px';
    if (focus) this.#picker.querySelector('button[data-zone]')?.focus();
  }

  #closePicker() {
    clearTimeout(this.#pickTimer);
    if (this.#picker) this.#picker.hidden = true;
    this.#pickFor = null;
    this.#pickWin = null;
  }

  // the arrows inside the open picker: left and right go from field to field, up and down from layout to layout; Escape closes and gives the keyboard back to the window
  #pickKey(e) {
    const fields = [...this.#picker.querySelectorAll('button[data-zone]')];
    const at = fields.indexOf(document.activeElement);
    if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); const win = this.#pickWin; this.#closePicker(); win?.querySelector('.d-wbar')?.focus(); return; }
    if (at < 0 || !['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown'].includes(e.key)) return;
    e.preventDefault();
    const groups = [...this.#picker.querySelectorAll('.d-sl')];
    const g = groups.findIndex((x) => x.contains(document.activeElement));
    if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') fields[(at + (e.key === 'ArrowRight' ? 1 : -1) + fields.length) % fields.length].focus();
    else groups[(g + (e.key === 'ArrowDown' ? 1 : -1) + groups.length) % groups.length].querySelector('button[data-zone]')?.focus();
  }

  // a window into a place of the work area (a half, a third, a quarter)
  #snapTo(win, zone) {
    if (!ZONES.includes(zone) && zone !== 'max') return;
    this.#setState(win, zone);
    this.#focus(win);
  }

  // a press outside the taskbar and its list closes the list
  #outside = (e) => {
    if (this.#pop && !this.#pop.hidden && !e.target.closest?.('.d-wlist, .d-keys a.d-dk[data-app], .d-keys .d-gk')) this.#closePop();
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
    const win = this.#make(this.#places, name, path, symbol ?? this.#placeSymbol(path) ?? this.querySelector('template#d-ptpl')?.content.querySelector('.ico'));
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

  // a place no link opened (a deep link, an address an app asks for): the picture of the desk's own link to it (its tile, its pin, its line in the start menu), the longest path that holds it; null: the places' own symbol
  #placeSymbol(path) {
    const links = [...document.querySelectorAll('b-desk a[href], .d-start a[href]')].filter((a) => !a.hasAttribute('data-frame') && !a.closest('.d-win') && a.querySelector('.ico, svg.icon'));
    const i = longestPlace(path, links.map((a) => this.#placeAt(a.getAttribute('href') ?? '')));
    return i < 0 ? null : this.#symbolOf(links[i]);
  }

  // ?open= of a deep link (decision 503): the place opens as a window; on a phone it fills the screen between the shell's bars (the class sw-app is Switch.js's mode)
  #deepLink(open) {
    if (this.#openPlace(open, '') && matchMedia(PHONE).matches) this.classList.add('sw-app');
    history.replaceState(null, '', location.pathname);      // the address is the desk's again: a reload does not open the window a second time
  }

  // a link to a place of this server, clicked in the desk, its panels or its menus, opens a window instead of leaving the desk
  #placeClick = (e) => {
    if (e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey || matchMedia(PHONE).matches || this.#switching) return;
    const a = e.target.closest?.('a[href]');
    if (!a || a.hasAttribute('data-frame') || a.hasAttribute('download') || (a.target && a.target !== '_self') || !a.closest('b-desk, .d-spot, .d-notices, .menu.d-menu, .d-start')) return;
    if (!this.#openPlace(a.getAttribute('href') ?? '', (a.getAttribute('aria-label') || a.textContent || '').trim().replace(/\s+/g, ' '), this.#symbolOf(a))) return;
    e.preventDefault();
    for (const p of document.querySelectorAll('[popover]:popover-open')) p.hidePopover?.();
    document.querySelector('.d-spot[open]')?.close?.();
  };

  // ---- what an app in a window may ask (decision 501, D3) ----

  // the origin of the address a window shows (never taken from a message); '' when it has none
  #originOf(win) { try { return new URL(win.dataset.href ?? '', location.href).origin; } catch { return ''; } }

  #frameOf(win) { return win.querySelector(':scope > .d-wbody > iframe'); }

  // what the server knows of the manifest of the app of <win> (decisions 475 and 1069): true it says Dock, false it does not, null not known yet. The mark is data-dock on the window, a tile or a key (a window made here has none of its own)
  #docked(win) {
    const marks = [win, ...document.querySelectorAll(`[data-dock][data-app="${CSS.escape(win.dataset.app ?? '')}"]`)].map((e) => e.getAttribute('data-dock')).filter((m) => m !== null);
    return marks.some((m) => m !== 'no') ? true : marks.length ? false : null;
  }

  // language, light or dark, density or colour changed at this server (decision 1138): the programs look at what counts for them. Said by the appearance page (AutoSave.js), or seen when this page is loaded again with another look
  #lookAt = 0;
  #looks = null;

  #watchLook() {
    if (typeof BroadcastChannel !== 'undefined') {
      this.#looks = new BroadcastChannel('base.look');
      this.#looks.addEventListener('message', () => this.#lookChanged());
    }
    const root = document.documentElement;
    const mine = [root.lang, root.dataset.scheme ?? '', root.dataset.density ?? '', document.querySelector('link[href^="/accent/"]')?.getAttribute('href') ?? ''].join('|');
    try {
      const kept = sessionStorage.getItem('base.desk.look');
      sessionStorage.setItem('base.desk.look', mine);
      if (kept !== null && kept !== mine) this.#lookChanged();
    } catch { /* storage is off: only the word of the appearance page */ }
  }

  #lookChanged() {
    this.#lookAt = Date.now();
    for (const win of this.#all) this.#tell(win, { t: 'base.desk.look' });
  }

  #message = (e) => {
    if (this.#appAsk(e)) return;      // on a phone too
    // the page a program shows (decision 1132): a phone keeps it for the next load
    if (e.data?.t === 'base.desk.at') { this.#standsAt(e); return; }
    if (matchMedia(PHONE).matches) { this.#phoneSaid(e); return; }      // the phone's desk is for a later round: only its Back is heard
    // the window is found by the source of the message: the frame this desk made, never a name in the message
    const win = this.#all.find((w) => { const f = this.#frameOf(w); return f && f.contentWindow && f.contentWindow === e.source; });
    if (!win) return;
    const back = acceptBack(e, this.#frameOf(win).contentWindow, this.#originOf(win));
    if (back) { this.#canBack.set(win, back.can); this.#backSaid(win, back.can); return; }
    const ask = acceptAsk(e, this.#frameOf(win).contentWindow, this.#originOf(win), this.#docked(win), location.origin);
    if (!ask) return;
    if (ask.kind !== 'open' && ask.kind !== 'title') { this.#fromProgram(win, ask); return; }      // a session, its front window, the bar: these come right after one another, no pause between them
    const now = Date.now();
    if (now - (this.#lastOpen.get(win) ?? 0) < 100) return;
    this.#lastOpen.set(win, now);
    if (ask.kind === 'title') this.#retitle(win, ask.title);
    else this.#openUrl(win, ask.url, ask.title);
  };

  #phoneSaid(e) {
    const win = this.#all.find((w) => { const f = this.#frameOf(w); return f && f.contentWindow === e.source; });
    const back = win && acceptBack(e, this.#frameOf(win).contentWindow, this.#originOf(win));
    if (back) this.#canBack.set(win, back.can);
  }

  /** Back of the phone's navigation with <win> in front (decision 1135, PhoneBack.js pageStep): its page goes one level up. False: it has nowhere to go, and the home screen is to show. */
  stepBack(win) {
    const step = pageStep({ framed: !!(win && this.#frameOf(win)), can: win ? this.#canBack.get(win) : undefined });
    if (step === 'ask') this.#tell(win, { t: 'base.desk.back' });
    else if (step === 'history') history.back();
    return step !== 'home';
  }

  #standsAt(e) {
    if (!matchMedia(PHONE).matches) return;
    const win = this.#all.find((w) => { const f = this.#frameOf(w); return f && f.contentWindow === e.source; });
    const said = win && acceptAt(e, this.#frameOf(win).contentWindow, this.#originOf(win));
    if (!said) return;
    // a page of this server: only one that may be a window at all (the server refuses the same)
    const at = this.#originOf(win) === location.origin ? this.#placeAt(said.url) : said.url;
    if (at) win.dataset.at = at;
  }

  // ---- back means back: the arrow in the title bar (decision 1065) ----

  // Every page has its arrow before its own heading, so the title bar has none (decision 1074). The one exception is a tab a desk of before was open in: it told the apps to hide theirs, they remember it as long as the tab lives, and a
  // newer desk cannot take that back; so in such a tab (a reload without the mark, or the mark an own page of before left) the title bar keeps the arrow until the tab is closed. A new tab never has it
  #inBar = (() => {
    try {
      let at = sessionStorage.getItem(ARROW_AT);
      if (!at) {
        const old = sessionStorage.getItem('base.backbar') !== null || ['reload', 'back_forward'].includes(performance.getEntriesByType('navigation')[0]?.type);
        sessionStorage.setItem(ARROW_AT, at = old ? 'bar' : 'page');
      }
      return at === 'bar';
    } catch { return false; }
  })();

  // the page says whether it can go back: the window shows the arrow and the page hears that it may hide its own. No address either way
  #backSaid(win, can) {
    if (!this.#inBar) return;
    const state = this.#backs.get(win) ?? { said: -Infinity, timer: 0 };
    this.#backs.set(win, state);
    if (state.timer) { clearTimeout(state.timer); state.timer = 0; }      // the word of the page that just loaded
    else state.said = performance.now();                                 // the word of a page about to load, or of the one shown
    state.spoke = true;
    this.#arrow(win, can);
    this.#keepSilent(win.dataset.app, false);
    this.#tell(win, { t: 'base.desk.backbar' });
  }

  // a page loaded: one that said nothing gets a grey arrow at once, and none when it stays silent
  #backLoaded(win) {
    const state = this.#backs.get(win) ?? { said: -Infinity, timer: 0 };
    this.#backs.set(win, state);
    clearTimeout(state.timer);
    state.timer = 0;
    const heard = performance.now() - state.said < BACK_FRESH;
    state.said = -Infinity;
    const button = win.querySelector(':scope > .d-wbar > .d-wback');
    if (heard || !button || button.hidden) return;
    this.#arrow(win, false);
    state.timer = setTimeout(() => { state.timer = 0; button.hidden = true; if (!state.spoke) this.#keepSilent(win.dataset.app, true); }, BACK_WAIT);      // one silent page does not make a silent app
  }

  // one button for the life of the window, only switched: it keeps the keyboard's focus. Off is aria-disabled, not disabled, for the same reason
  #arrow(win, can) {
    const button = win.querySelector(':scope > .d-wbar > .d-wback');
    if (!button) return;
    button.hidden = false;
    button.setAttribute('aria-disabled', String(!can));
  }

  #silentApps() { try { const v = JSON.parse(localStorage.getItem(SILENT) ?? '[]'); return Array.isArray(v) ? v : []; } catch { return []; } }

  #keepSilent(app, silent) {
    const list = this.#silentApps();
    if (!app || list.includes(app) === silent) return;
    try { localStorage.setItem(SILENT, JSON.stringify(silent ? [...list, app] : list.filter((a) => a !== app))); } catch { /* storage is off: a silent app moves each time */ }
  }

  // ---- a page of this server asks for an app of this desk (decision 1049, OpenInDesk.js) ----

  // yes or no over the port the page sent; yes opens only when the page says "go" (a page that stopped waiting never says it, so exactly one of window and new tab happens). True: the message was this kind.
  #appAsk(e) {
    if (e.data?.t !== 'base.desk.app') return false;
    const port = e.ports?.[0];
    const win = this.#all.find((w) => { const f = this.#frameOf(w); return f && f.contentWindow && f.contentWindow === e.source; });
    if (!port || !win) return true;
    const apps = this.#tiles();
    const ask = acceptOpen(e, this.#frameOf(win).contentWindow, this.#originOf(win), { origin: location.origin, apps });
    const tile = ask && apps.find((a) => a.id === ask.app && a.href.startsWith(new URL(ask.url).origin))?.link;
    const full = tile && !this.#windowsOf(ask.app).length && this.#all.length >= MAX && !matchMedia(PHONE).matches;
    const yes = !!tile && !full;
    if (yes) { port.addEventListener('message', (m) => { if (m.data === 'go') this.#openApp(tile, ask); }); port.start(); }
    port.postMessage(yes);      // only true or false leaves the desk here
    return true;
  }

  // only tiles the desk page itself wrote: what a window shows is in its frame and not in this document
  #tiles() { return [...document.querySelectorAll('a.tl[data-app][data-frame]')].map((link) => ({ id: link.dataset.app, href: absolute(link.getAttribute('href') ?? ''), link })); }

  // a notice or a hit of the search that leads into an app of the desk opens it there, not in a new tab (decision 1145); an app that is open keeps its window and gets another one at that address
  #appLink = (e) => {
    if (e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey || this.#switching) return;
    const link = e.target instanceof Element ? e.target.closest('.d-notices a[target="_blank"], .d-spot a[target="_blank"], .toasts a[target="_blank"]') : null;
    if (!link) return;
    const apps = this.#tiles();
    const ask = appFor(link.href, { origin: location.origin, apps });
    const tile = ask && apps.find((a) => a.id === ask.app && a.href.startsWith(new URL(ask.url).origin))?.link;
    if (!tile) return;
    const win = this.#windowsOf(ask.app).at(-1);
    if (!win && this.#all.length >= MAX && !matchMedia(PHONE).matches) return;
    e.preventDefault();
    link.closest('[popover]:popover-open')?.hidePopover();
    if (win) { this.#openUrl(win, ask.url, ''); if (matchMedia(PHONE).matches) this.classList.add('sw-app'); } else this.#openApp(tile, { url: ask.url, title: '' });
  };

  // as a click on the tile: an open window of the app only comes to the front (what the person does in it stays), a new one shows the asked address
  #openApp(tile, { url, title }) {
    const open = this.#windowsOf(tile.dataset.app);
    const have = open.find((w) => absolute(w.dataset.href ?? '') === url) ?? open.at(-1);
    if (have) this.#focus(have);
    else {
      if (!this.openLink(tile)) return;
      const win = this.#windowsOf(tile.dataset.app)[0];
      if (!win) return;
      if (!win.hasAttribute('data-own') && absolute(win.dataset.href ?? '') !== url) this.#showAt(win, url);
      if (title) this.#retitle(win, title);
    }
    if (matchMedia(PHONE).matches) this.classList.add('sw-app');
  }

  #showAt(win, url) {
    win.dataset.href = url;
    delete win.dataset.at;
    const frame = this.#frameOf(win);
    if (frame) frame.src = deskAs(url);
    this.#apartAt(win, url);
  }

  // ---- a program with sessions of other machines in its window (the Remote app; the owner's reference of 18 Dec) ----

  // what the frame of <win> told: hello (a new page in the window: what the old one told is forgotten, and the desk says what it takes), a session with its windows (or its end), its front window, its bar
  #fromProgram(win, ask) {
    if (ask.kind === 'hello') { this.#forgetFrame(win); this.#tell(win, { t: 'base.desk.hello', can: ['session', 'bar', 'launch', 'groups', 'title', 'tray', 'meter', 'give', 'sizing'] }); return; }
    if (ask.kind === 'bar') { this.#programBar(win, ask.tools); return; }
    if (ask.kind === 'keys') { this.#allKeys.want(win, ask.all); this.#holdKeys(); if (document.activeElement === document.body || win.contains(document.activeElement)) this.#typeInto(win); return; }
    if (ask.kind === 'front') {
      // only the window in front may say which of its machine's windows is in front, and only of a session it told; a session in the background never takes the front
      const key = this.#frames.key(win, ask.id);
      if (!win.classList.contains('focus') || !this.#frames.owns(win, key)) return;
      this.activateRemote(key, ask.win);
      win.classList.add('focus');
      return;
    }
    if (ask.end) { this.setSession(this.#frames.end(win, ask.id), '', null); return; }
    const programs = ask.programs ?? ask.pins?.map((p) => ({ app: p.app, name: p.title }));      // a program of before decision 969 names its programs by its pins
    this.setSession(this.#frames.tell(win, ask.id), ask.name, ask.windows, { raw: ask.id, programs, path: ask.path, mark: ask.mark });
  }

  // the window closed or shows a new page: its sessions, its bar and its wish for the keys are forgotten (a stale row of its menu then acts on nothing)
  #forgetFrame(win) {
    for (const key of this.#frames.forget(win)) this.setSession(key, '', null);
    this.#programBar(win, []);
    this.#allKeys.forget(win);
    this.#holdKeys();
  }

  // a message to the frame of <win>: to the origin of its address only (never '*'), so nobody else can read it
  #tell(win, message) {
    const frame = this.#frameOf(win), origin = this.#originOf(win);
    if (!frame || !frame.contentWindow || !origin || origin === 'null') return;
    try { frame.contentWindow.postMessage(message, origin); } catch { /* the frame went */ }
  }

  // the program's bar in the title bar of its window (one bar, decision 850; drawn by ProgramBar.js, decision 971): the title stays for the screen reader; no tools: the plain title again
  #programBar(win, tools) { programBar(win, tools, this, (e) => this.#toolPressed(win, e)); }

  // a tool was pressed: the program opens its menu in its frame, under the tool (x and w from the frame's left edge)
  #toolPressed(win, e) {
    const b = e.target.closest('button.d-wtool');
    const frame = this.#frameOf(win);
    if (!b || !frame) return;
    if (!win.classList.contains('focus')) this.#focus(win);
    const fr = frame.getBoundingClientRect(), br = b.getBoundingClientRect();
    this.#tell(win, { t: 'base.desk.tool', id: b.dataset.tool, x: Math.round(br.left - fr.left), w: Math.round(br.width) });
    this.#typeInto(win);
  }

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
      return { app: w.dataset.app, href: this.#kept(w.dataset.href ?? ''), x: round3(g.x), y: round3(g.y), w: round3(g.w), h: round3(g.h), state: this.#state(w), was: w.dataset.was };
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
    noteRecent(id);
    const have = this.#windowsOf(id);
    if (have.length) { this.#focus(have.find((w) => absolute(w.dataset.href ?? '') === href) ?? have.at(-1)); return true; }
    const kept = this.#closedOwn.get(id);
    if (kept) { this.#closedOwn.delete(id); this.#work.append(kept); this.#focus(kept); return true; }      // an own program comes back with its content
    const tpl = [...this.querySelectorAll('template.d-owntpl')].find((t) => t.dataset.app === id);      // a program the host draws itself, not open yet (DeskFrame.OwnApps)
    if (tpl) {
      const win = document.importNode(tpl.content.firstElementChild, true);
      this.#startAt(win, id);
      this.#work.append(win);
      this.#adopt(win);
      this.#focus(win);
      this.#arrive(win);
      return true;
    }
    const name = nameOf(link);
    return !!this.#make(id, name, href, link.querySelector('.ico'));
  }

  // where a new window opens: as the last window of the app was closed, full or snapped too; a first one, and one beside an open window of the same app, under the wall's icon row (decision 843)
  #startAt(win, app) {
    const kept = this.#windowsOf(app).length ? null : keptPlace(closedAt(), app);
    this.#place(win, kept ?? startPlace(this.#all.length, this.#work.getBoundingClientRect().height));
    if (kept && kept.state !== 'normal') win.classList.add('st-' + kept.state);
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
    this.#apartAt(win, href);
    this.#startAt(win, id);
    this.#work.append(win);
    this.#adopt(win);
    this.#focus(win);
    this.#arrive(win);
    return win;
  }

  // closing a window changes the front only when it was the one in front: closing another one (from the window list) never switches to anything
  #close(win) {
    const wasFront = win.classList.contains('focus');
    const had = wasFront || win.contains(document.activeElement);
    if (this.#drag?.win === win) this.#drag.gesture.cancel();      // while its frame is still there to hear that the drag ended
    if (win.dataset.app && !matchMedia(PHONE).matches) {      // a phone shows every window over the whole screen: that is no place to remember
      try { localStorage.setItem(CLOSED_AT, JSON.stringify(keepPlace(closedAt(), win.dataset.app, this.#geom(win), this.#state(win), win.dataset.was))); } catch { /* a browser that keeps nothing opens it at the usual place */ }
    }
    if (win.hasAttribute('data-own') && win.dataset.app) { win.classList.remove('focus'); this.#closedOwn.set(win.dataset.app, win); }
    this.#forgetFrame(win);
    win.remove();
    if (wasFront) this.#next(); else this.#sync(true);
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

  // the "Open" line of the server's menu of a key (a page without script shows it; with script the key has no menu of the server's)
  #keyAct(what, item) {
    if (!item || what !== '#open') return;
    if (!this.#open(item)) window.open(deskAs(item.href), '_blank', 'noopener');
  }

  // true full screen (decision 819): the window covers the whole screen, taskbar and all, and the browser's own full screen is asked for; Escape or the browser's way out ends it. Never saved (a snapped or maximised window keeps its place).
  #fullscreen(win) {
    const on = !win.classList.contains('fs');
    for (const w of this.#all) w.classList.remove('fs');
    this.classList.toggle('has-fs', on);
    if (on) { win.classList.add('fs'); this.#focus(win); this.requestFullscreen?.().catch(() => {}); }
    else if (document.fullscreenElement) document.exitFullscreen?.().catch(() => {});
  }

  // full screen came or went: the desk's own (a window over everything) or a program's in its frame
  #fullscreenChange = () => {
    const full = document.fullscreenElement;
    if (!full) { for (const w of this.#all) w.classList.remove('fs'); this.classList.remove('has-fs'); }
    this.#holdKeys();
  };

  // all keys for the program in front that wants them, while something is in full screen (FrameKeys.js); asked whenever one of these changes: its message, full screen, the window in front, a close or a reload
  #holdKeys() {
    const front = this.#all.find((w) => w.classList.contains('focus')) ?? null;
    this.#allKeys.check({ front, frame: front && this.#frameOf(front), named: front && this.#asks()[front.dataset.app], full: document.fullscreenElement });
  }

  // a window in front whose program wants all keys (a remote computer) has the keyboard without a press into it: the focus goes into its frame, once the press that brought it to the front is done; a field the person types in keeps it.
  // Every other program is left as it was
  #typeInto(win) {
    if (!this.#allKeys.wants(win)) return;
    setTimeout(() => { if (win.classList.contains('focus') && this.#allKeys.wants(win) && !isTextTarget(document.activeElement)) this.#frameOf(win)?.focus({ preventScroll: true }); }, 0);
  }

  // "Show desktop" (the bar at the right end of the taskbar): every open window goes to the taskbar; the next press brings back those it took, in their order, when none was opened or brought back in between
  #shown = [];
  #showDesktop() {
    const open = this.#all.filter((w) => this.#state(w) !== 'min');
    if (open.length) {
      this.#shown = open.sort((a, b) => (parseInt(a.style.zIndex, 10) || Z0) - (parseInt(b.style.zIndex, 10) || Z0));
      for (const w of open) { this.#setState(w, 'min'); w.classList.remove('focus'); }
      this.#sync(true);
      return;
    }
    const back = this.#shown.filter((w) => w.isConnected);
    this.#shown = [];
    for (const w of back) this.#focus(w);
  }

  #toggleMax(win) {
    this.#setState(win, this.#state(win) === 'max' ? 'normal' : 'max');
    this.#focus(win);
  }

  // ---- the events ----

  #click = (e) => {
    if (performance.now() < this.#swallowUntil) { this.#swallowUntil = 0; e.preventDefault(); e.stopPropagation(); return; }      // the release after a long press on the maximise button
    const wline = e.target.closest?.('b-context[data-context="window"] .menu a[href^="#"]');
    if (wline) {
      e.preventDefault();
      e.stopPropagation();
      wline.closest('details')?.removeAttribute('open');
      const win = wline.closest('.d-work > .d-win');
      const what = wline.getAttribute('href');
      if (!win) return;
      if (what === '#layouts') this.#openPicker(win, win.querySelector('.d-wbar').getBoundingClientRect(), 'below');
      else if (what === '#full') this.#fullscreen(win);
      else if (what === '#reload') this.#reload(win);
      else if (what === '#move') this.#moveMode(win);
      else if (what === '#min') { this.#setState(win, 'min'); win.classList.remove('focus'); this.#next(); }
      else if (what === '#max') this.#toggleMax(win);
      else if (what === '#close') this.#close(win);
      return;
    }
    const line = e.target.closest?.('b-context[data-context="dock"] .menu a[href^="#"]');
    if (line) {
      e.preventDefault();
      e.stopPropagation();
      line.closest('details')?.removeAttribute('open');
      this.#keyAct(line.getAttribute('href'), line.closest('b-context').querySelector('a.d-dk'));
      return;
    }
    const zone = e.target.closest?.('.d-snaps button[data-zone]');
    if (zone) {
      const win = this.#pickWin ?? this.#pickFor?.closest('.d-work > .d-win');
      this.#closePicker();
      if (win) this.#snapTo(win, zone.dataset.zone);
      return;
    }
    if (e.target.closest?.('.tray-div[data-act="desktop"]')) { e.preventDefault(); this.#showDesktop(); return; }
    const gk = e.target.closest?.('.d-keys .d-gk');
    if (gk && e.button === 0) { e.preventDefault(); this.#groups.press(gk); return; }
    const tb = e.target.closest?.('.d-keys a.d-dk[data-app]');
    if (tb && e.button === 0 && !e.metaKey && !e.ctrlKey && !e.shiftKey && !e.altKey && this.#taskbar(tb, e.detail === 0)) { e.preventDefault(); return; }
    const act = e.target.closest('[data-act]');
    const win = e.target.closest('.d-work > .d-win');
    if (act && win) {
      e.preventDefault();
      if (act.dataset.act === 'close') this.#close(win);
      else if (act.dataset.act === 'min') { this.#setState(win, 'min'); win.classList.remove('focus'); this.#next(); }
      else if (act.dataset.act === 'max') { this.#closePicker(); this.#toggleMax(win); }
      else if (act.dataset.act === 'reload') this.#reload(win);
      else if (act.dataset.act === 'back') { if (act.getAttribute('aria-disabled') !== 'true') this.#tell(win, { t: 'base.desk.back' }); }
      return;
    }
    // the icons on the wall (decision 506): one click opens (the owner, 21 Dec: a drag is a press held, so a plain click can open); without this script an icon is a plain link
    const folder = e.target.closest('.d-icons button.tl.folder');
    if (folder && e.button === 0 && !e.metaKey && !e.ctrlKey && !e.shiftKey && !e.altKey) {
      // a folder: the same select and open as an app; its own click would toggle the panel, so the two clicks of a double-click would open and shut it
      e.preventDefault();
      this.querySelector('.d-icons .sel')?.classList.remove('sel');
      folder.classList.add('sel');
      const panel = document.getElementById(folder.getAttribute('popovertarget') ?? '');
      if (panel && !panel.matches(':popover-open')) panel.showPopover?.();
      return;
    }
    const icon = e.target.closest('.d-icons a.tl');
    if (!e.target.closest('.d-icons .tl')) this.querySelector('.d-icons .sel')?.classList.remove('sel');
    if (icon && e.button === 0 && !e.metaKey && !e.ctrlKey && !e.shiftKey && !e.altKey) {
      this.querySelector('.d-icons .sel')?.classList.remove('sel');
      icon.classList.add('sel');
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

  // a right click on the maximise button shows the layouts (the same picker as the hover, for a person with a mouse who does not wait)
  #ctx = (e) => {
    const key = e.target.closest?.('.d-keys a.d-dk[data-app], .d-keys .d-gk');
    if (key && !this.#switching) { e.preventDefault(); e.stopPropagation(); this.#keyMenu(key); return; }      // the key's own menu, not the menu host's
    if (this.#pop && !this.#pop.hidden && !e.target.closest?.('.d-wlist')) this.#closePop();
    const max = e.target.closest?.('.d-wc[data-act="max"]');
    if (!max || this.#switching) return;
    const win = max.closest('.d-work > .d-win');
    if (!win) return;
    e.preventDefault();
    e.stopPropagation();
    this.#pickFor = max;
    this.#openPicker(win, max.getBoundingClientRect(), 'below', e.clientX === 0 && e.clientY === 0);
  };

  // a finger held on the maximise button shows the layouts (a finger cannot hover); the release after it does not maximise
  #holdMax(e, max) {
    const from = { x: e.clientX, y: e.clientY };
    const stop = () => { clearTimeout(timer); removeEventListener('pointermove', move, true); removeEventListener('pointerup', stop, true); removeEventListener('pointercancel', stop, true); };
    const move = (m) => { if (Math.hypot(m.clientX - from.x, m.clientY - from.y) > 10) stop(); };
    const timer = setTimeout(() => {
      stop();
      const win = max.closest('.d-work > .d-win');
      if (!win) return;
      this.#swallowUntil = performance.now() + 900;
      this.#pickFor = max;
      this.#openPicker(win, max.getBoundingClientRect(), 'below', false);
    }, 450);
    addEventListener('pointermove', move, true);
    addEventListener('pointerup', stop, true);
    addEventListener('pointercancel', stop, true);
  }

  #pointerdown = (e) => {
    if (e.pointerType === 'mouse' && e.button !== 0) return;
    if (this.#switching) return;      // a thumbnail or a card is chosen, not moved (Switch.js)
    const key = e.target.closest?.('.d-keys a.d-dk[data-app], .d-keys .d-gk');
    if (key) { this.#keyDown(e, key); return; }
    const win = e.target.closest('.d-work > .d-win');
    if (!win) return;
    const maxButton = e.pointerType === 'touch' ? e.target.closest('.d-wc[data-act="max"]') : null;
    if (maxButton) this.#holdMax(e, maxButton);
    if (!win.classList.contains('focus')) this.#focus(win);
    const handle = e.target.closest('.d-rs');
    if (handle) { if (e.pointerType !== 'touch') e.preventDefault(); this.#start(e, win, 'resize', handle.dataset.edge); return; }
    // the title bar moves the window, also where a program's tools stand (a press that does not move stays a press on the tool)
    if (e.target.closest('.d-wbar') && !e.target.closest('button:not(.d-wtool), a, summary, .menu')) {
      // a mouse: no text selection and no ghost picture from the first press; a finger: a long press drags, and the long press is not the menu host's (the helper opens the menu when the finger lets go without moving)
      if (e.pointerType === 'touch') e.stopPropagation(); else e.preventDefault();
      this.#start(e, win, 'move', '');
      this.#typeInto(win);
    }
  };

  // the Menu key or Shift+F10 on a key of the taskbar opens its menu (before the server's menu host sees it)
  #keyMenuKey = (e) => {
    if (!(e.key === 'ContextMenu' || (e.shiftKey && e.key === 'F10')) || this.#switching) return;
    const key = e.target.closest?.('.d-keys a.d-dk[data-app], .d-keys .d-gk');
    if (!key) return;
    e.preventDefault();
    e.stopPropagation();
    this.#keyMenu(key, true);
  };

  #key = (e) => {
    if (this.#switching) return;
    // Tab goes round inside an open list or menu of the taskbar (past its end the keyboard stood on the page with the menu still open and Escape did nothing), else inside the active window: from its last stop to its first, Shift+Tab the other way
    if (e.key === 'Tab' && !e.altKey && !e.ctrlKey && !e.metaKey) {
      if (this.#pop && !this.#pop.hidden && this.#pop.contains(e.target)) {
        const rows = [...this.#pop.querySelectorAll('button')].filter((b) => !b.disabled && b.checkVisibility({ visibilityProperty: true }));
        const to = menuTab(rows.length, rows.indexOf(e.target), e.shiftKey);
        if (to >= 0) { e.preventDefault(); rows[to].focus(); }
        return;
      }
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
    if (e.key === 'Escape' && this.#pop && !this.#pop.hidden) { const back = this.#popFor?.item; e.preventDefault(); this.#closePop(); back?.focus(); return; }
    if (e.key === 'Escape' && this.classList.contains('has-fs') && !document.fullscreenElement) { const fs = this.#all.find((w) => w.classList.contains('fs')); if (fs) { e.preventDefault(); this.#fullscreen(fs); return; } }
    const maxKey = e.target.closest?.('.d-wc[data-act="max"]');
    if (maxKey && (e.key === 'ArrowDown' || e.key === 'ContextMenu' || (e.shiftKey && e.key === 'F10'))) {
      const win = maxKey.closest('.d-work > .d-win');
      if (win) { e.preventDefault(); e.stopPropagation(); this.#pickFor = maxKey; this.#openPicker(win, maxKey.getBoundingClientRect(), 'below'); return; }
    }
    // the open picker has its own keys
    if (this.#picker && !this.#picker.hidden && (e.target.closest?.('.d-snaps') || e.key === 'Escape')) { this.#pickKey(e); if (e.defaultPrevented) return; }
    // the desk's own keys (DeskKeys.js: configurable, never a key of the browser or the system, never in a text field) act on the window in front
    if (!isTextTarget(e.target) && (e.altKey || e.shiftKey)) {
      const hit = matchBinding(this.#bindings, e);
      const front = hit ? this.#all.find((w) => w.classList.contains('focus') && this.#state(w) !== 'min') : null;
      if (hit && front) {
        e.preventDefault();
        if (hit.id === 'layouts') this.#openPicker(front, front.querySelector('.d-wbar')?.getBoundingClientRect() ?? front.getBoundingClientRect(), 'below');
        else if (hit.id === 'full') this.#fullscreen(front);
        else {
          const next = snapStep(this.#state(front), 'Arrow' + hit.id.slice(5).replace(/^./, (c) => c.toUpperCase()));
          if (next === 'min') { this.#setState(front, 'min'); front.classList.remove('focus'); this.#next(); return; }
          this.#setState(front, next);
          this.#focus(front);
        }
        return;
      }
    }
    const bar = e.target.closest?.('.d-wbar');
    const win = bar?.closest('.d-win');
    if (!win) return;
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
      Object.assign(g, this.#bounded({ ...g, x: g.x + dx, y: g.y + dy }, rect));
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

  // a window moves or resizes: the gesture (slop, long press of a finger, Escape, one write a frame, no text selection) is the shared helper's (Drag.js); what it means is here
  #start(e, win, mode, edge) {
    if (this.#drag) return;
    const rect = this.#work.getBoundingClientRect();
    const was = this.#state(win);
    const bar = win.getBoundingClientRect();
    const grab = bar.width ? (e.clientX - bar.left) / bar.width : 0.5;
    let base = this.#geom(win);
    const start = { ...base };    // where the window was: a cancelled drag puts it back
    const minW = Math.min(320, rect.width * 0.9) / rect.width;
    const minH = Math.min(200, rect.height * 0.9) / rect.height;
    let origin = { x: e.clientX, y: e.clientY };
    let took = false;             // a snapped or filling window has been taken out under the pointer
    let snap = null;
    let shift = { x: 0, y: 0 };
    let want = null;              // the place a resize wrote last
    const head = e.target.closest?.('.d-wbar');
    const gesture = dragGesture(e, {
      hold: mode === 'resize' ? 0 : undefined,
      onStart: () => {
        this.classList.add('dragging');
        win.classList.add('moving');
        if (mode === 'resize') this.#tell(win, { t: 'base.desk.sizing', on: true });      // a program may hold its own picture back while its window changes size (decision 1047)
      },
      onMove: (p) => {
        // a snapped or filling window is taken out under the pointer, by the same share of its width where it was held (at the first move: a long press alone changes nothing)
        if (mode === 'move' && was !== 'normal' && !took) {
          took = true;
          this.#setState(win, 'normal');
          base = { ...base, x: clamp((p.x - rect.left) / rect.width - base.w * grab, 0, 1 - base.w), y: clamp((p.y - rect.top) / rect.height, 0, 1 - base.h) };
          origin = { x: p.x, y: p.y };
          this.#place(win, base);
          return;
        }
        const dx = (p.x - origin.x) / rect.width;
        const dy = (p.y - origin.y) / rect.height;
        if (mode === 'move') {
          // move: the window is shifted by the compositor (translate), nothing is laid out again
          const { x, y } = this.#bounded({ ...base, x: base.x + dx, y: base.y + dy }, rect);
          shift = { x: (x - base.x) * rect.width, y: (y - base.y) * rect.height };
          win.style.translate = `${shift.x}px ${shift.y}px`;
          snap = zoneAt(p.x - rect.left, p.y - rect.top, rect);
          this.#show(snap);
          return;
        }
        let { x, y, w, h } = base;
        if (edge.includes('e')) w = clamp(base.w + dx, minW, 1 - base.x);
        if (edge.includes('s')) h = clamp(base.h + dy, minH, 1 - base.y);
        if (edge.includes('w')) { x = clamp(base.x + dx, 0, base.x + base.w - minW); w = base.x + base.w - x; }
        if (edge.includes('n')) { y = clamp(base.y + dy, 0, base.y + base.h - minH); h = base.y + base.h - y; }
        want = { x, y, w, h };
        this.#place(win, want);      // resize changes the box: written once a frame (the helper calls this once a frame)
      },
      // a finger that long-pressed the title bar and let go without moving gets the window menu, as a long press of a menu host does anywhere
      onTap: (p) => { if (mode === 'move' && head) head.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: p.x, clientY: p.y, button: 2 })); },
      onAbort: () => { this.#drag = null; },      // a click that never became a drag
      onEnd: (p, cancelled) => {
        this.classList.remove('dragging');
        this.#show(null);
        this.#drag = null;
        if (mode === 'resize') this.#tell(win, { t: 'base.desk.sizing', on: false });      // also when the drag is broken off: a lost pointer, Escape, the window closed
        // written back: a cancelled move goes back to where it was
        if (cancelled) { win.style.translate = ''; this.#setState(win, was); this.#place(win, start); win.classList.remove('moving'); }
        else if (mode === 'move') {
          const g = this.#bounded({ ...base, x: base.x + shift.x / rect.width, y: base.y + shift.y / rect.height }, rect);
          win.style.translate = '';
          this.#place(win, g);
          // a snap takes its place at once, without a glide (the owner, 21 Dec); the transitions come back two frames later
          if (snap) this.#setState(win, snap);
          requestAnimationFrame(() => requestAnimationFrame(() => win.classList.remove('moving')));
        } else { if (want) this.#place(win, want); win.classList.remove('moving'); }
        this.#sync(true);
      },
    });
    this.#drag = { win, gesture };
  }

  #geomOf(g) { return { x: g.x, y: g.y, w: g.w, h: g.h }; }

  // a place a window may have: partly past the left, right and bottom edge, KEEP px always on the screen, the title bar never above the top
  #bounded(g, rect) {
    const kx = Math.min(KEEP, rect.width * 0.2) / rect.width, ky = BAR / rect.height;
    return { ...g, x: clamp(g.x, kx - g.w, 1 - kx), y: clamp(g.y, 0, 1 - ky) };
  }

  // the program in a window is loaded again (the reload button and the window menu); a frame of another origin is reloaded by setting its address again
  #reload(win) {
    const frame = this.#frameOf(win);
    if (!frame) return;
    try { frame.contentWindow?.location.reload(); } catch { frame.src = frame.src; }
  }

  // "Move" of the window menu (like Windows): the window follows the pointer until a click, the arrows move it too; Enter keeps the place, Escape puts it back
  #moveMode(win) {
    if (this.#state(win) !== 'normal') this.#setState(win, 'normal');
    this.#focus(win);
    const rect = this.#work.getBoundingClientRect();
    const start = this.#geom(win);
    let g = { ...start }, last = null;
    win.classList.add('moving');
    this.classList.add('dragging');
    const move = (e) => {
      if (last) { g = this.#bounded({ ...g, x: g.x + (e.clientX - last.x) / rect.width, y: g.y + (e.clientY - last.y) / rect.height }, rect); this.#place(win, g); }
      last = { x: e.clientX, y: e.clientY };
    };
    const key = (e) => {
      const dx = e.key === 'ArrowLeft' ? -STEP : e.key === 'ArrowRight' ? STEP : 0, dy = e.key === 'ArrowUp' ? -STEP : e.key === 'ArrowDown' ? STEP : 0;
      if (dx || dy) { g = this.#bounded({ ...g, x: g.x + dx, y: g.y + dy }, rect); this.#place(win, g); }
      else if (e.key === 'Enter') done(false);
      else if (e.key === 'Escape') done(true);
      else return;
      e.preventDefault();
      e.stopPropagation();
    };
    const press = (e) => { e.preventDefault(); e.stopPropagation(); this.#swallowUntil = performance.now() + 600; done(false); };
    const done = (cancel) => {
      removeEventListener('pointermove', move, true);
      removeEventListener('keydown', key, true);
      removeEventListener('pointerdown', press, true);
      if (cancel) this.#place(win, start);
      win.classList.remove('moving');
      this.classList.remove('dragging');
      this.#sync(true);
    };
    addEventListener('pointermove', move, true);
    addEventListener('keydown', key, true);
    setTimeout(() => addEventListener('pointerdown', press, true), 0);
  }
}

customElements.define('b-desk', BDesk);
