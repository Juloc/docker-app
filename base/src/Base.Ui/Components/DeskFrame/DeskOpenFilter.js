// What the desk accepts from an app's window when the app asks for a window or sets its title (decision 501, SEC-05), and from a program with sessions of other machines its sessions, their windows and its bar: ONE pure function, no DOM, so a test can run it in node. A message counts only when ALL of this holds: it comes from the
// window of the frame the desk made for the app (event.source), from exactly the origin of that app (event.origin), and it has the fixed shape {t: "base.desk.open", url, title?} or {t: "base.desk.title", title}. The url must be an address of
// THAT app's origin (relative to it, or absolute at it; any other origin, javascript:, data: and the like are refused), the title is text of at most MAX_TITLE characters. Anything else gives null and the desk drops it silently.
// The result holds only what the desk may use: an address of the app's own origin and plain text (the desk sets textContent, never markup).
export const MAX_TITLE = 120;
export const MAX_URL = 2000;

const plain = (v) => {
  if (v === null || typeof v !== 'object' || Array.isArray(v)) return false;
  const p = Object.getPrototypeOf(v);
  return p === Object.prototype || p === null;
};

// control characters (and the line and paragraph separators) never belong in a title
const CONTROL = /[\u0000-\u001f\u007f-\u009f\u2028\u2029]/g;

/** the title as plain text: no control characters, trimmed, cut to MAX_TITLE characters (not in the middle of a character); a huge string is cut first, so its length costs nothing */
export function cleanTitle(s) {
  if (s.length > 4 * MAX_TITLE) s = s.slice(0, 4 * MAX_TITLE);
  s = s.replace(CONTROL, ' ').trim();
  const chars = Array.from(s);
  return chars.length > MAX_TITLE ? chars.slice(0, MAX_TITLE).join('').trim() : s;
}

/** the address as an absolute one at the app's origin, or null (relative addresses are resolved against the origin; another origin, a scheme that is not http(s), a user or a space is refused) */
export function cleanUrl(url, appOrigin) {
  if (typeof url !== 'string' || url === '' || url.length > MAX_URL || /[\u0000-\u0020\u007f-\u009f]/.test(url)) return null;
  let u;
  try { u = new URL(url, appOrigin + '/'); } catch { return null; }
  if ((u.protocol !== 'https:' && u.protocol !== 'http:') || u.origin !== appOrigin || u.username || u.password) return null;
  return u.href;
}

// ---- a program that shows sessions of other machines (the Remote app, decision 850 and the owner's reference of 18 Dec): it tells the desk its sessions, their windows and its bar ----
// Every id is plain text of a fixed shape; titles and names go through cleanTitle; lists have a cap; a list with one entry of the wrong shape drops the whole message (no half-read list).
export const MAX_ID = 64, MAX_WINDOWS = 64, MAX_PINS = 32, MAX_TOOLS = 12, MAX_NAME = 80;
/** the icons a bar tool may name: names of the kit's sprite, nothing else */
export const TOOL_ICONS = ['grid', 'keyboard', 'monitor', 'clipboard', 'folder', 'key', 'volume', 'volume-off', 'more', 'wifi', 'terminal', 'plus', 'mic', 'mic-off', 'cpu', 'memory', 'disk', 'plug'];
export const DOTS = ['ok', 'warn', 'off', 'rec'], TONES = ['warn', 'bad'];
const ID = /^[A-Za-z0-9._:-]{1,64}$/;
const TOOL_ID = /^[a-z0-9-]{1,32}$/;
const isId = (v) => typeof v === 'string' && ID.test(v);
const optText = (v) => v === undefined || typeof v === 'string';
const cutName = (s) => { const c = Array.from(cleanTitle(s)); return c.length > MAX_NAME ? c.slice(0, MAX_NAME).join('').trim() : c.join(''); };

/** the windows of a session: [{id, app, title, min}] or null */
export function cleanWindows(list) {
  if (!Array.isArray(list) || list.length > MAX_WINDOWS) return null;
  const out = [], seen = new Set();
  for (const w of list) {
    if (!plain(w) || !isId(w.id) || !isId(w.app) || !optText(w.title) || (w.min !== undefined && typeof w.min !== 'boolean') || seen.has(w.id)) return null;
    seen.add(w.id);
    out.push({ id: w.id, app: w.app, title: cleanTitle(w.title ?? ''), min: !!w.min });
  }
  return out;
}

/** the programs pinned for that machine, in their order: [{app, title}] or null */
export function cleanPins(list) {
  if (!Array.isArray(list) || list.length > MAX_PINS) return null;
  const out = [], seen = new Set();
  for (const p of list) {
    if (!plain(p) || !isId(p.app) || !optText(p.title) || seen.has(p.app)) return null;
    seen.add(p.app);
    out.push({ app: p.app, title: cleanTitle(p.title ?? '') });
  }
  return out;
}

/**
 * the tools of a program's bar in the title bar: [{id, icon?, label, text?, count?, dot?, chevron?, pill?, go?, on?, end?, tone?, part?, mark?}] or null. go: the main button; on: its word in the accent colour; end: at the right (the numbers);
 * tone: how the numbers stand; part: a transfer, 0 to 100; mark: the machine's mark before the name. A picture this desk does not know falls away alone, the tool stays (decision 971): a newer program keeps its bar.
 * Since decision 1047 also tray (a name of the shape of an id: neighbours with the same one stand in one set-in bar), open (its menu is open), meter (0 to 100: the bar beside the words), give (1 to 9: the desk may leave the tool out when
 * the bar is full, the smallest first) and, on a tool with go, colour (0 to 9 of the fixed row). One of these that is wrong falls away alone; a field this desk does not know is dropped, never the bar.
 */
export function cleanTools(list) {
  if (!Array.isArray(list) || list.length > MAX_TOOLS) return null;
  const out = [], seen = new Set();
  for (const x of list) {
    if (!plain(x) || typeof x.id !== 'string' || !TOOL_ID.test(x.id) || seen.has(x.id) || typeof x.label !== 'string' || !optText(x.text)) return null;
    if (x.icon !== undefined && typeof x.icon !== 'string') return null;
    if (x.part !== undefined && !(typeof x.part === 'number' && x.part >= 0 && x.part <= 100)) return null;
    if (x.tone !== undefined && !TONES.includes(x.tone)) return null;
    if (x.count !== undefined && !(Number.isInteger(x.count) && x.count >= 0 && x.count <= 999)) return null;
    if (x.dot !== undefined && !DOTS.includes(x.dot)) return null;
    for (const k of ['chevron', 'pill', 'go', 'on', 'end']) if (x[k] !== undefined && typeof x[k] !== 'boolean') return null;
    seen.add(x.id);
    const t = { id: x.id, label: cleanTitle(x.label), text: cleanTitle(x.text ?? '') };
    if (TOOL_ICONS.includes(x.icon)) t.icon = x.icon;
    if (x.count !== undefined) t.count = x.count;
    if (x.dot) t.dot = x.dot;
    t.chevron = !!x.chevron; t.pill = !!x.pill;
    for (const k of ['go', 'on', 'end']) if (x[k]) t[k] = true;
    if (x.tone) t.tone = x.tone;
    if (x.part !== undefined) t.part = x.part;
    if (typeof x.tray === 'string' && TOOL_ID.test(x.tray)) t.tray = x.tray;
    if (x.open === true) t.open = true;
    if (typeof x.meter === 'number' && x.meter >= 0 && x.meter <= 100) t.meter = x.meter;
    if (Number.isInteger(x.give) && x.give >= 1 && x.give <= 9) t.give = x.give;
    if (t.go && Number.isInteger(x.colour) && x.colour >= 0 && x.colour <= 9) t.colour = x.colour;
    if (x.mark !== undefined) { const mark = cleanMark(x.mark); if (mark) t.mark = mark; }
    out.push(t);
  }
  return out;
}

// ---- what a session may say beside its windows (decision 969): where it opens again, how its machine is marked, what its programs are called and look like. All of it is foreign text; one field that is wrong falls away alone ----
export const MAX_PATH = 300, MAX_PROGRAMS = 80, MAX_ICON = 16 * 1024;
export const KINDS = ['desktop', 'terminal'];
const ICON = /^data:image\/png;base64,[A-Za-z0-9+/]+={0,2}$/;

/** the address of a session inside its app: a path that begins with one "/", without "//", backslash, space or control character; else null */
export const cleanPath = (v) => (typeof v === 'string' && v.length <= MAX_PATH && v.startsWith('/') && !v.includes('//') && !v.includes('\\') && !/[\u0000-\u0020\u007f-\u009f\u2028\u2029]/.test(v) ? v : null);

// a label of at most three visible characters (ServerMark draws what it takes); else ''
const cleanLabel = (v) => {
  const s = typeof v === 'string' ? v.trim() : '';
  if (!s || s.length > 8 || /\p{Cc}/u.test(s)) return '';
  return [...new Intl.Segmenter().segment(s)].length <= 3 ? s : '';
};

/** the mark of the machine: {colour: 0..9 or null (made from the id), label (or ''), kind}; null when the message has none */
export function cleanMark(v) {
  if (!plain(v)) return null;
  return { colour: Number.isInteger(v.colour) && v.colour >= 0 && v.colour <= 9 ? v.colour : null, label: cleanLabel(v.label), kind: KINDS.includes(v.kind) ? v.kind : 'desktop' };
}

/** the programs of the machine: [{app, name, icon}] ('' for a name or picture that is missing or refused) or null; only a small PNG carried in the message is a picture */
export function cleanPrograms(list) {
  if (!Array.isArray(list) || list.length > MAX_PROGRAMS) return null;
  const out = [], seen = new Set();
  for (const p of list) {
    if (!plain(p) || !isId(p.app) || !optText(p.name) || seen.has(p.app)) return null;
    seen.add(p.app);
    out.push({ app: p.app, name: cutName(p.name ?? ''), icon: typeof p.icon === 'string' && p.icon.length <= MAX_ICON && ICON.test(p.icon) ? p.icon : '' });
  }
  return out;
}

// ---- a page of the desk's own server asks for an app of the desk (decision 1049): the address must lie at the origin of a tile the desk page wrote ----
function cleanApp(data, appOrigin, own) {
  if (!own || appOrigin !== own.origin || typeof data.url !== 'string' || !/^https?:[/]{2}/i.test(data.url) || (data.title !== undefined && typeof data.title !== 'string')) return null;
  let found = null, deep = -1;
  for (const app of own.apps ?? []) {
    let at;
    try { at = new URL(app.href); } catch { continue; }
    const url = cleanUrl(data.url, at.origin);
    if (!url) continue;
    // several apps behind one origin: the one whose tile leads deepest into the asked path
    const path = new URL(url).pathname, base = at.pathname.replace(/\/+$/, '');
    const depth = path === base || path.startsWith(base + '/') ? base.length : 0;
    if (depth > deep) { found = { kind: 'app', app: app.id, url, title: cleanTitle(data.title ?? '') }; deep = depth; }
  }
  return found;
}

/** The app of the desk an address of another origin belongs to, for a link the desk's own page shows (decision 1145): {app, url} or null; <own> as for {@link acceptOpen}. */
export function appFor(url, own) {
  const found = cleanApp({ url }, own?.origin, own);
  return found && new URL(found.url).origin !== own.origin ? { app: found.app, url: found.url } : null;
}

/**
 * What the desk may do for this message, or null (drop it): {kind: 'open', url, title} or {kind: 'title', title}; from a program with sessions also
 * {kind: 'hello'}, {kind: 'session', id, name, windows, pins, path, mark, programs} (null when not sent or, for path and mark, not right; an empty list of windows is a session without windows), {kind: 'session', id, end: true}, {kind: 'front', id, win}, {kind: 'bar', tools} and {kind: 'keys', all}.
 * @param event       {data, origin, source} of the message event
 * @param frameWindow the contentWindow of the app's iframe the desk holds (the source must be exactly this window)
 * @param appOrigin   the origin of the address the window shows (never taken from the message)
 * @param own         only for {t: "base.desk.app"}: {origin: the desk's own origin, apps: [{id, href}] of the tiles the desk page wrote}; the result is {kind: 'app', app, url, title}
 */
export function acceptOpen(event, frameWindow, appOrigin, own) {
  if (!event || !frameWindow || event.source !== frameWindow) return null;
  if (typeof appOrigin !== 'string' || appOrigin === '' || appOrigin === 'null' || event.origin !== appOrigin) return null;
  const data = event.data;
  if (!plain(data)) return null;
  if (data.t === 'base.desk.app') return cleanApp(data, appOrigin, own);
  if (data.t === 'base.desk.open') {
    const url = cleanUrl(data.url, appOrigin);
    if (!url) return null;
    if (data.title !== undefined && typeof data.title !== 'string') return null;
    return { kind: 'open', url, title: cleanTitle(data.title ?? '') };
  }
  if (data.t === 'base.desk.title') {
    if (typeof data.title !== 'string') return null;
    return { kind: 'title', title: cleanTitle(data.title) };
  }
  if (data.t === 'base.desk.hello') return { kind: 'hello' };
  if (data.t === 'base.desk.session') {
    if (!isId(data.id)) return null;
    if (data.end === true) return { kind: 'session', id: data.id, end: true };
    if (typeof data.name !== 'string') return null;
    const windows = cleanWindows(data.windows);
    if (!windows) return null;
    let pins = null;
    if (data.pins !== undefined) { pins = cleanPins(data.pins); if (!pins) return null; }
    let programs = null;
    if (data.programs !== undefined) { programs = cleanPrograms(data.programs); if (!programs) return null; }
    return { kind: 'session', id: data.id, name: cutName(data.name), windows, pins, path: cleanPath(data.path), mark: cleanMark(data.mark), programs };
  }
  if (data.t === 'base.desk.front') {
    if (!isId(data.id) || !isId(data.win)) return null;
    return { kind: 'front', id: data.id, win: data.win };
  }
  if (data.t === 'base.desk.keys') return typeof data.all === 'boolean' ? { kind: 'keys', all: data.all } : null;
  if (data.t === 'base.desk.bar') {
    const tools = cleanTools(data.tools);
    return tools ? { kind: 'bar', tools } : null;
  }
  return null;
}

/**
 * {@link acceptOpen} for a window of the desk (decision 1069): every frame says whether it can go back ({@link acceptBack}); anything else is refused from an app whose manifest is known not to opt in (<c>dock</c> false, decision 475), unless
 * the page is the desk's own server's (<c>ownOrigin</c>). While the manifest is not known (<c>dock</c> null) the window is heard.
 */
export function acceptAsk(event, frameWindow, appOrigin, dock, ownOrigin) {
  return dock === false && appOrigin !== ownOrigin ? null : acceptOpen(event, frameWindow, appOrigin);
}

// whether a path of this server may be shown as a window of its own place (the server refuses the same, DeskPlaces.OpenPath): it is decoded first, so %73ign-out is sign-out, and compared without case;
// not the desk itself, no //, backslash or control character, and no door or API by whole segment (/connect and /connect/x, not /connections)
export function placeAllowed(pathname, deskPath) {
  let p;
  try { p = decodeURIComponent(pathname); } catch { return false; }
  if (p.includes('//') || p.includes('\\') || /[\u0000-\u001f\u007f]/.test(p)) return false;
  p = p.toLowerCase();
  if (p.replace(/\/+$/, '') === String(deskPath).toLowerCase().replace(/\/+$/, '')) return false;
  return !/^\/(api|sign-in|sign-out|account-switch|connect|oidc|\.well-known)(\/|$)/.test(p);
}

// What a program in a window may ask the browser for beside what the sandbox lets through: its own full screen and writing the clipboard after a press, as in its own tab. The microphone and reading the clipboard
// (and sound without a press) only for a program the desk names (data-asks, written by the server from what the owner connected); without this list the browser refuses them all to another address, and says nothing.
const ASKS = ['microphone', 'clipboard-read', 'autoplay'];
export const allowOf = (named) => ['fullscreen', 'clipboard-write', ...String(named ?? '').split(/\s+/).filter((n, i, all) => ASKS.includes(n) && all.indexOf(n) === i)].join('; ');

// Whether the desk names "keys" for this app: then it holds all keys for its program in full screen when the program says that it wants them (FrameKeys.js, decision 967).
export const wantsKeys = (named) => String(named ?? '').split(/\s+/).includes('keys');

/**
 * The page in a window says whether it can go back (decision 1061, Return.js): {kind: 'back', can}, or null (drop it). The same rule of window and origin as {@link acceptOpen}, a function of its own so that a desk that does not
 * draw the arrow yet takes nothing of it. The message is exactly {t: "base.desk.back", can}: no address, nothing else. The desk answers {t: "base.desk.backbar"} (it draws the arrow) and {t: "base.desk.back"} (go back).
 */
export function acceptBack(event, frameWindow, appOrigin) {
  if (!event || !frameWindow || event.source !== frameWindow) return null;
  if (typeof appOrigin !== 'string' || appOrigin === '' || appOrigin === 'null' || event.origin !== appOrigin) return null;
  const data = event.data;
  if (!plain(data) || data.t !== 'base.desk.back' || typeof data.can !== 'boolean' || Object.keys(data).length !== 2) return null;
  return { kind: 'back', can: data.can };
}

/**
 * The page in a window says where it stands (decision 1132): {kind: 'at', url}, or null (drop it). The same rule of window and origin as {@link acceptOpen}; every program may say it, like back (decision 1069): the desk only opens
 * this window there again after a reload. The message is exactly {t: "base.desk.at", url}, an address of that origin of at most 2000 characters.
 */
export function acceptAt(event, frameWindow, appOrigin) {
  if (!event || !frameWindow || event.source !== frameWindow) return null;
  if (typeof appOrigin !== 'string' || appOrigin === '' || appOrigin === 'null' || event.origin !== appOrigin) return null;
  const data = event.data;
  if (!plain(data) || data.t !== 'base.desk.at' || typeof data.url !== 'string' || data.url.length > MAX_URL || Object.keys(data).length !== 2) return null;
  let url;
  try { url = new URL(data.url); } catch { return null; }
  return url.origin === appOrigin && !url.username && !url.password ? { kind: 'at', url: url.href } : null;
}
