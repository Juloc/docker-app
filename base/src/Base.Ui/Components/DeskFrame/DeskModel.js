// What the taskbar knows about windows, as pure functions (decision 819, no DOM): Desk.js builds the entries from its windows and from the sessions of a remote desk, and draws what these functions say.
//   entry = { session, id, app, title, min, front }   session '' is this desk's own window, anything else is the id of a remote session; id is the window's id inside that session.
// A key of the taskbar belongs to one app of one session. A local app and a remote app are the same thing to every function here: one key, one stroke rule, one list.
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

/**
 * Drops what no longer exists: an entry of a remote session that is not live, or of a window the session no longer lists. live is a Map of session id to the Set of window ids of that session; the desk's own windows
 * (session '') are always live, the desk reads them itself. A menu or list that was made before a session changed holds refs; the same check (resolve) drops them at the time of the click.
 */
export function dropStale(entries, live) {
  return entries.filter((e) => !e.session || (live.get(e.session)?.has(e.id) ?? false));
}

/** the remote sessions that have a window, in the order they were first seen: session id -> its entries */
export function sessionsOf(entries) {
  const out = new Map();
  for (const e of entries) {
    if (!e.session) continue;
    if (!out.has(e.session)) out.set(e.session, []);
    out.get(e.session).push(e);
  }
  return out;
}

/**
 * The session whose programs the remote group of the taskbar shows (one group, never two): the session of the front window when a remote window is in front; else the one that was active last, while it still has a window
 * (a local app in front leaves the last session in the group, away); else the first one; '' when no session has a window.
 */
export function activeSession(entries, last) {
  const sessions = sessionsOf(entries);
  const front = entries.find((e) => e.session && e.front && !e.min);
  if (front) return front.session;
  if (last && sessions.has(last)) return last;
  return sessions.keys().next().value ?? '';
}

/** the keys of the remote group: the programs (apps) of the active session in the order they were first seen, each with its windows; the programs of another session are not in the group */
export function groupKeys(entries, session) {
  if (!session) return [];
  const out = new Map();
  for (const e of entries) {
    if (e.session !== session) continue;
    if (!out.has(e.app)) out.set(e.app, []);
    out.get(e.app).push(e);
  }
  return [...out].map(([app, list]) => ({ app, list }));
}

/** the rows of the list the remote key opens when there are several sessions: one per session (also one whose windows are all minimised); the active session's row is the current one, and `front` says the window in front is one of its windows */
export function sessionRows(entries, active, front = null) {
  return [...sessionsOf(entries)].map(([session, list]) => ({ session, current: session === active, front: !!front && front.session === session, min: list.every((e) => e.min) }));
}

/** the window a click on a session's row brings to the front: the one that was last in front there while it exists, else the first that is not minimised, else the first; null when the session is gone */
export function sessionTarget(entries, session, lastId) {
  const list = entries.filter((e) => e.session === session);
  return list.find((e) => e.id === lastId) ?? list.find((e) => !e.min) ?? list[0] ?? null;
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
 * A local app that has exactly one window titled like the app: "minimise" (in front), "restore" (minimised) or "bring to front", then "close window". Else one row per window (title, minimised or a tick, a round X that closes only that window).
 * No window: "open". A remote program also offers "new window" under its rows. The last line pins or unpins; a separator stands after window rows only.
 */
export function keyMenu(list, { name = '', pinned = false, remote = false, front = null } = {}) {
  const out = [];
  if (list.length === 1 && !remote && list[0].title === name) {
    const e = list[0];
    out.push({ type: 'mode', mode: e === front ? 'min' : e.min ? 'restore' : 'front', ref: refOf(e) }, { type: 'close', ref: refOf(e) });
  } else if (list.length) {
    for (const e of list) out.push({ type: 'row', ref: refOf(e), title: e.title, min: !!e.min, current: e === front });
    out.push({ type: 'sep' });
    if (remote) out.push({ type: 'new' });
  } else out.push({ type: 'open' });
  out.push({ type: 'pin', on: !pinned });
  return out;
}

/** the menu of the remote key: one row per session (a tick for the one in front, a round X that ends it), then the program list of the active session, then pin or unpin */
export function remoteMenu(sessions, { pinned = false, programs = false } = {}) {
  const out = sessions.map((s) => ({ type: 'session', session: s.session, current: !!s.front }));
  out.push({ type: 'sep' });
  if (programs) out.push({ type: 'programs' });
  out.push({ type: 'pin', on: !pinned });
  return out;
}

/**
 * The keys of the remote group for one session, in order: its pinned programs and the programs that have a window, in the order the person gave (saved) and else the host's pins first, then the open ones as they were first seen. Each key has
 * its windows (none for a pinned program that is not running) and says whether it is pinned.
 */
export function sessionKeys(entries, session, pins = [], saved = []) {
  if (!session) return [];
  const open = groupKeys(entries, session);
  const lists = new Map(open.map((k) => [k.app, k.list]));
  const names = [...new Set([...pins, ...open.map((k) => k.app)])];
  return mergeOrder(names, saved).map((app) => ({ app, list: lists.get(app) ?? [], pinned: pins.includes(app) }));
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
