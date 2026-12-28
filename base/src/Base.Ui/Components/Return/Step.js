// Back closes the topmost window over the page first (decision 1067). A window that a script opens (the dialog of DialogHost.js, the side panel of a table, the large picture of a gallery) puts ONE entry into the history
// of the same document (history.state.baseStep is its depth): Back, a swipe and the phone's key then close the window and the page under it stays where it was. Closing it by X, Escape or Save takes its entry out again.
//   opened({ el, close, url }) -> { done(), show(el, url), open }     close() only takes the window away, it never touches the history; done() resolves when the entry is gone
// Everything that moves the history goes through one queue: a push waits for a traversal on its way. In a frame the history is shared with the other apps, so an entry is only traversed when nothing was added since
// (history.length, below 50); else it stays and only loses its mark. Never a push without a window, never a push to take a Back back: Chrome's Back skips an entry nobody touched.
import { onPage } from './dom.js';
import { leaveOr } from './LeaveGuard.js';

const MOST = 50, WAIT = 500;

/** What a popstate means for the `count` layers: `depth` is baseStep of the entry now, `index` its place (Navigation API), `top` the place of the top layer's entry. A fragment navigation goes on, so it is no Back. */
export function popped({ depth, count, index = null, top = null }) {
  if (depth > count) return 'onto';
  if (depth < count && (index === null || top === null || index < top)) return 'back';
  return 'stay';
}

/** Whether X may traverse: where the history is shared (a frame, or a page with frames) only when no other app has added an entry since the push, and the list is not full (it then drops old ones and keeps its length). */
export const mayTraverse = (shared, then, now) => !shared || (now === then && now < MOST);

/** Where to go from a step without its window: -1 back, 1 on (the person came by Forward from the entry before and there is one after it), 0 nowhere (a frame). */
export const bounce = ({ framed, from = null, index = null, forward = false }) => framed ? 0 : from !== null && index !== null && from === index - 1 && forward ? 1 : -1;

const layers = [];
let tail = null, waiting = null, came = null, restoration = null;

const framed = () => window.parent !== window;
// the history is shared: a frame of a desk, or a page that holds frames itself (the desk)
const shared = () => framed() || window.length > 0;
const at = () => globalThis.navigation?.currentEntry?.index ?? null;
const depthNow = () => history.state?.baseStep ?? 0;
const current = (layer) => depthNow() === layer.depth && (layer.index === null || at() === layer.index);

// one move of the history after the other; a task that returns nothing is over at once
function queue(task) {
  let next;
  if (tail) next = tail.then(task);
  else {
    const running = task();
    if (!running) return Promise.resolve();
    next = running;
  }
  const mine = next.finally(() => { if (tail === mine) tail = null; });
  tail = mine;
  return mine;
}

// a traversal of our own: over at its popstate, at the latest after WAIT
const move = (delta) => new Promise((resolve) => {
  const end = () => { clearTimeout(timer); waiting = null; resolve(); };
  const timer = setTimeout(end, WAIT);
  waiting = end;
  history.go(delta);
});

// while a window is open the browser must not restore a scroll place on the way back: the page under it stays where the person left it. The page's own entry carries baseStill meanwhile: a link of the window may leave from here,
// and coming back to it later the browser would show the top
function still() {
  if (restoration === null) {
    restoration = history.scrollRestoration ?? 'auto';
    if (!depthNow()) history.replaceState({ ...history.state, baseStill: true }, '');
  }
  history.scrollRestoration = 'manual';
}

/** The page was left while a window was open and is back now, in a new document: true once, and the scroll place is Return.js's to set. */
export function leftOpen() {
  if (!history.state?.baseStill || layers.length) return false;
  unmark();
  history.scrollRestoration = 'auto';
  return true;
}

function unmark(url) {
  const { baseStep, baseStill, ...rest } = history.state ?? {};
  history.replaceState(rest, '', url);
}

function settle() {
  setTimeout(() => {
    if (layers.length || depthNow() || (restoration === null && !history.state?.baseStill)) return;      // null with the mark: the window was adopted after a reload
    history.scrollRestoration = restoration ?? 'auto';
    restoration = null;
    if (history.state?.baseStill) unmark();
  }, 0);
}

/** A window was opened by script: it gets its entry (`url`: an address of its own). `adopt`: the server wrote it on an entry that is a step already (a reload), nothing is pushed; `under` is then the page's own address. */
export function opened({ el, close, url = null, adopt = false, under = null }) {
  prune();
  const layer = { el, close, url, depth: layers.length + 1, pushed: adopt, under, index: adopt ? at() : null, length: NaN, gone: null };
  layers.push(layer);
  layer.done = () => done(layer);
  if (!adopt) {
    queue(() => {
      if (layer.gone) return;
      still();
      layer.under = location.href;
      const { baseStill, ...state } = history.state ?? {};
      history.pushState({ ...state, baseStep: layer.depth, baseBare: !layer.url }, '', layer.url ?? undefined);
      Object.assign(layer, { pushed: true, length: history.length, index: at() });
    });
  }
  return {
    done: layer.done,
    get open() { return layers.includes(layer); },
    /** Another content of the same window (the next row of a side panel): no new entry. */
    show(next, address) {
      layer.el = next;
      layer.url = address;
      if (layer.pushed && current(layer)) history.replaceState(history.state, '', address);
    },
  };
}

function done(layer) {
  if (layer.gone) return layer.gone;
  const i = layers.indexOf(layer);
  if (i >= 0) layers.splice(i, 1);
  layer.gone = Promise.resolve();      // already now: a push still waiting is not made any more
  if (i < 0) return layer.gone;
  layer.gone = queue(() => {
    if (!layer.pushed || !current(layer)) return;
    if (!mayTraverse(shared(), layer.length, history.length)) {
      unmark(layer.url ? layer.under : undefined);      // the entry stays, but not the address of a window that is closed
      settle();
      return;
    }
    return move(-1).then(settle);
  });
  return layer.gone;
}

// what is small and open on top of a window closes alone: the question, a list, a menu, a popover (not the window itself)
function closeSmall(el) {
  const asking = document.querySelector('dialog.asking-discard');
  if (asking) { asking.close(); return true; }
  // a list of the base (Dropdown.js, DatePicker.js, ZoneChoice.js) closes by a press beside it; button -1, so a filter bar does not wait for the click that follows
  // a picker's sheet that is a window of its own (a clock, a calendar on a phone) goes like any window
  const list = document.querySelector('.dd-list, .zpop');
  if (list && list !== el) { document.body.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, button: -1 })); return true; }
  const menu = el.querySelector?.('details[open] > .menu');
  if (menu) { menu.parentElement.open = false; return true; }
  const popover = [...(el.querySelectorAll?.(':popover-open') ?? []), ...document.querySelectorAll('[popover="auto"]:popover-open')].find((p) => p !== el && !p.contains(el));
  if (popover) { popover.hidePopover(); return true; }
  return false;
}

function drop(layer) {
  layer.close();
  layer.done();
}

// Back went down to `depth`: the windows above it close from the top; one that must stay puts the history where it was
function back(depth) {
  while (layers.length > depth) {
    const top = layers.at(-1), up = layers.length - depth;
    if (closeSmall(top.el) || leaveOr(top.el, () => drop(top))) { queue(() => move(up)); return; }
  }
  settle();
}

// a step whose window is not there (Forward, a reload): on to where the person was going
function land(from, tries = 0) {
  if (depthNow() <= layers.length || tries > 8) return;
  const index = at();
  const delta = bounce({ framed: framed(), from, index, forward: !!globalThis.navigation?.canGoForward });
  if (delta) queue(() => move(delta).then(() => land(index, tries + 1)));
}

// a window whose element is gone (bfcache, a soft page change) is forgotten, without a traversal
function prune() {
  for (let i = layers.length - 1; i >= 0; i--) if (!layers[i].el.isConnected) layers.splice(i, 1);
}

function onPop(from = came) {
  if (waiting) { waiting(); return; }
  prune();
  const depth = depthNow();
  const what = popped({ depth, count: layers.length, index: at(), top: layers.at(-1)?.index ?? null });
  if (what === 'onto') land(from);
  else if (what === 'back') back(depth);
}

/** Whether a traversal to the entry at `index` only opens or closes a window over the content shown (SoftNav.js must not load anything for it). */
export function onlyWindow(index) {
  if (waiting) return true;
  const depth = depthNow(), now = at();
  return depth > 0 && now !== null && index < now && index >= now - depth;
}

function start() {
  addEventListener('popstate', () => onPop());
  globalThis.navigation?.addEventListener('currententrychange', (event) => { came = event.from?.index ?? null; });
  addEventListener('pageshow', (event) => { if (event.persisted) onPop(globalThis.navigation?.activation?.from?.index ?? null); });
  // coming back to this document later restores its scroll place as ever
  addEventListener('pagehide', () => { if (restoration !== null) history.scrollRestoration = restoration; });
  // after every module has run: a panel the server wrote is adopted first (Table.js)
  const first = () => setTimeout(() => land(globalThis.navigation?.activation?.from?.index ?? null), 0);
  if (document.readyState === 'complete') first(); else addEventListener('DOMContentLoaded', first, { once: true });
  onPage(prune);
}

if (typeof document !== 'undefined') start();
