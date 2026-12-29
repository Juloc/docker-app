// What the taskbar knows about windows, as pure functions (decision 819, no DOM): Desk.js builds the entries from its windows and from the sessions of a remote desk, and draws what these functions say.
//   entry = { session, id, app, title, min, front }   session '' is this desk's own window, anything else is the id of a remote session; id is the window's id inside that session.
// A key of the taskbar belongs to one app of one session (the desk's own windows are session ''). The groups of the sessions of other machines are DeskGroups.js (decision 969).
export const MAX_STROKES = 2;

export const keyOf = (e) => (e.session || '') + '|' + e.app;

/** the entries grouped by key (session and app), in the order they were first seen */
export function groupEntries(entries) {
  const groups = new Map();
  for (const e of entries) {
    const key = keyOf(e);
    if (!groups.has(key)) groups.set(key, []);
    groups.get(key).push(e);
  }
  return groups;
}

/** the front window: the one that has the focus and is not minimised; none when everything is minimised or there is no window */
export const frontOf = (entries) => entries.find((e) => e.front && !e.min) ?? null;

/**
 * The strokes under the key of one app. The ACTIVE app (the one that holds the front window) shows one long accent stroke, and two short ones when it has several open windows (a minimised one is still open: MAX_STROKES);
 * an app that is open in the background shows one short grey stroke; an app with no window shows none. Never a number: a number on a key is for notices.
 */
export function strokes(list, front) {
  if (!list.length) return { accent: 0, grey: false };
  if (front && list.includes(front)) return { accent: Math.min(list.length, MAX_STROKES), grey: false };
  return { accent: 0, grey: true };
}

/** the rows of the window list of one key: one per window, with its title; the row of the front window is the current one */
export function rows(list, front) {
  return list.map((e) => ({ session: e.session || '', id: e.id, title: e.title, current: e === front, min: !!e.min }));
}

/** the window a row (or a menu line) refers to, if it still exists in the session it was made for; null when it is gone (a stale row) */
export function resolve(entries, ref) {
  if (!ref) return null;
  return entries.find((e) => (e.session || '') === (ref.session || '') && e.id === ref.id) ?? null;
}

/**
 * What the X of a row closes: exactly the one window the row names, in the session the row was made for, or nothing when it is gone. It never names another window, and the answer says nothing about switching: closing does
 * not activate the window first.
 */
export function closeTarget(entries, ref) {
  const e = resolve(entries, ref);
  return e ? { session: e.session || '', id: e.id } : null;
}

/** the room the wall's icon row takes at the top of the work area (icon 54 px, name, margin): a new window starts below it; maximise and the snap layouts still use the whole area (decision 843) */
export const WALL_ROW = 112;

/**
 * Where the n-th new window without a saved place opens, as fractions of the work area: under the wall's row, each one a little lower and further right than the one before (a cascade of six), and never
 * lower than the area allows. workH is the height of the work area in px.
 */
export function startPlace(n, workH) {
  const top = Math.min(WALL_ROW / Math.max(workH, 1), 0.3);
  const k = ((n % 6) + 6) % 6;
  const h = Math.min(0.72, 1 - top - 0.06 - k * 0.03);
  return { x: 0.06 + k * 0.03, y: top + k * 0.03, w: 0.6, h: Math.max(h, 0.3) };
}

/** The states of a window that are a place of the work area; a window that comes back is one of them or floats (normal), never minimised. */
const PLACES = ['max', 'left', 'right', 'tl', 'tr', 'bl', 'br', 'third1', 'third2', 'third3', 'l23', 'r23'];
const KEPT_MAX = 60;
const share = (v, lo, hi) => typeof v === 'number' && v >= lo && v <= hi;

/** The place an app's window had when it was closed ({x, y, w, h, state}), out of what this browser kept; null when nothing usable is kept. A window that would lie out of reach is not usable. */
export function keptPlace(kept, app) {
  const p = kept && typeof kept === 'object' && Object.hasOwn(kept, app) ? kept[app] : null;
  if (!p || !share(p.x, -0.9, 0.95) || !share(p.y, 0, 0.95) || !share(p.w, 0.05, 1) || !share(p.h, 0.05, 1) || p.x + p.w < 0.05) return null;
  return { x: p.x, y: p.y, w: p.w, h: p.h, state: PLACES.includes(p.state) ? p.state : 'normal' };
}

/** What is kept after a window of <app> closed: its place and what it was (full, a half, floating; a minimised one: what it was before). The apps closed longest ago go when there are too many. */
export function keepPlace(kept, app, place, state, was) {
  const rest = Object.entries(kept && typeof kept === 'object' && !Array.isArray(kept) ? kept : {}).filter(([id]) => id !== app);
  const real = state === 'min' ? was : state;
  return Object.fromEntries([...rest, [app, { x: place.x, y: place.y, w: place.w, h: place.h, state: PLACES.includes(real) ? real : 'normal' }]].slice(-KEPT_MAX));
}

// ---- the keys of the taskbar: states, menus, order (the owner's reference of 22 Dec) ----

/** what a key says about its windows: idle (none, a program that can be started), min (one, minimised), active (one or more with the front window), open (in the background); `count` is the number of windows */
export function keyState(list, front) {
  if (!list.length) return { state: 'idle', count: 0 };
  if (front && list.includes(front)) return { state: 'active', count: list.length };
  if (list.length === 1 && list[0].min) return { state: 'min', count: 1 };
  return { state: 'open', count: list.length };
}

const refOf = (e) => ({ session: e.session || '', id: e.id });

/**
 * The lines of the right-click menu of a key, as a plan (the script draws it; every line that acts on a window carries the ref { session, id } of that window and is looked up again when it is used, so a line that went stale does nothing).
 * An app that has exactly one window titled like the app: "minimise" (in front), "restore" (minimised) or "bring to front", then "close window". Else one row per window (title, minimised or a tick, a round X that closes only that window).
 * No window: "open". The last line pins or unpins; a separator stands before it.
 */
export function keyMenu(list, { name = '', pinned = false, front = null } = {}) {
  const out = [];
  if (list.length === 1 && list[0].title === name) {
    const e = list[0];
    out.push({ type: 'mode', mode: e === front ? 'min' : e.min ? 'restore' : 'front', ref: refOf(e) }, { type: 'close', ref: refOf(e) });
  } else if (list.length) {
    for (const e of list) out.push({ type: 'row', ref: refOf(e), title: e.title, min: !!e.min, current: e === front });
  } else out.push({ type: 'open' });
  out.push({ type: 'sep' }, { type: 'pin', on: !pinned });
  return out;
}

/**
 * The order of the keys after the person arranged them (saved, a list of key names): the saved ones that still exist first, in the saved order, and a key the person never placed goes in front of the next key that was placed (the end when none is), so a new key stays near where it came.
 */
export function mergeOrder(current, saved = []) {
  const have = new Set(current);
  const out = [...new Set(saved)].filter((k) => have.has(k));
  const placed = new Set(out);
  current.forEach((k, i) => {
    if (placed.has(k)) return;
    let at = out.length;
    for (let j = i + 1; j < current.length; j++) { if (placed.has(current[j])) { at = out.indexOf(current[j]); break; } }
    out.splice(at, 0, k);
    placed.add(k);
  });
  return out;
}

/** the list with the element at `from` moved so that it stands at `to` (the others keep their order) */
export function moveTo(list, from, to) {
  const out = [...list];
  if (from < 0 || from >= out.length) return out;
  const [x] = out.splice(from, 1);
  out.splice(Math.max(0, Math.min(to, out.length)), 0, x);
  return out;
}

export const SORT_OFF = 68;       // px above or below the bar a key may be carried and still be dropped
export const SORT_SIDE = 38;      // px beyond the ends of the bar
export const SORT_EDGE = 18;      // px from an end of the bar where it scrolls
export const SORT_STEP = 6;       // px the bar scrolls in a frame

/** a drop counts only near the bar: no more than SORT_OFF px up or down, and no more than SORT_SIDE px beyond its ends */
export const sortValid = (dy, px, left, right) => Math.abs(dy) < SORT_OFF && px > left - SORT_SIDE && px < right + SORT_SIDE;

/** how the bar scrolls while a key is carried near its end: -SORT_STEP at the left end, SORT_STEP at the right end, else 0 */
export const edgeScroll = (px, left, right) => (px < left + SORT_EDGE ? -SORT_STEP : px > right - SORT_EDGE ? SORT_STEP : 0);

/**
 * The place a carried key has reached: it starts at index `start` among keys of `widths` (px, the gap between them is `gap`) and has moved `delta` px sideways (the scroll of the bar included). It passes a neighbour when it is over
 * more than half of it.
 */
export function sortIndex(start, delta, widths, gap = 0) {
  let i = start, passed = 0;
  const sign = delta < 0 ? -1 : 1;
  for (let n = i + sign; n >= 0 && n < widths.length; n += sign) {
    const w = widths[n] + gap;
    if (Math.abs(delta) < passed + w / 2) break;
    passed += w;
    i = n;
  }
  return i;
}

/** where a key dropped at x (px) goes among keys with the given left edges and widths: after every key whose middle is left of x; `omit` is an index that does not count (the key itself) */
export function dropIndex(x, boxes, omit = -1) {
  let i = 0;
  boxes.forEach((b, n) => { if (n !== omit && x >= b.left + b.width / 2) i++; });
  return i;
}

/** Tab in a list or menu of the taskbar goes round inside it, so the keyboard never leaves it open behind: the row to focus when the browser's own step would leave, else -1 (the browser steps). <at> is -1 on the list itself. */
export const menuTab = (count, at, back) => (!count ? -1 : back ? (at <= 0 ? count - 1 : -1) : at === count - 1 ? 0 : -1);

// which of <places> (paths of this server, with or without query) holds <path>: the longest one that is the path or a folder of it; "/" holds nothing. -1: none
export function longestPlace(path, places) {
  const at = String(path).split(/[?#]/)[0];
  let best = -1, length = 1;
  places.forEach((place, i) => {
    const name = String(place ?? '').split(/[?#]/)[0].replace(/\/$/, '');
    if (name.length > length && (at === name || at.startsWith(name + '/'))) { best = i; length = name.length; }
  });
  return best;
}
