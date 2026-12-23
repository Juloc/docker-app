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
export const TOOL_ICONS = ['grid', 'keyboard', 'monitor', 'clipboard', 'folder', 'key', 'volume', 'more'];
export const DOTS = ['ok', 'warn', 'off'];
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

/** the tools of a program's bar in the title bar: [{id, icon?, label, text?, count?, dot?, chevron?, pill?}] or null */
export function cleanTools(list) {
  if (!Array.isArray(list) || list.length > MAX_TOOLS) return null;
  const out = [], seen = new Set();
  for (const x of list) {
    if (!plain(x) || typeof x.id !== 'string' || !TOOL_ID.test(x.id) || seen.has(x.id) || typeof x.label !== 'string' || !optText(x.text)) return null;
    if (x.icon !== undefined && !TOOL_ICONS.includes(x.icon)) return null;
    if (x.count !== undefined && !(Number.isInteger(x.count) && x.count >= 0 && x.count <= 999)) return null;
    if (x.dot !== undefined && !DOTS.includes(x.dot)) return null;
    for (const k of ['chevron', 'pill']) if (x[k] !== undefined && typeof x[k] !== 'boolean') return null;
    seen.add(x.id);
    const t = { id: x.id, label: cleanTitle(x.label), text: cleanTitle(x.text ?? '') };
    if (x.icon) t.icon = x.icon;
    if (x.count !== undefined) t.count = x.count;
    if (x.dot) t.dot = x.dot;
    t.chevron = !!x.chevron; t.pill = !!x.pill;
    out.push(t);
  }
  return out;
}

/**
 * What the desk may do for this message, or null (drop it): {kind: 'open', url, title} or {kind: 'title', title}; from a program with sessions also
 * {kind: 'hello'}, {kind: 'session', id, name, windows, pins} (pins: null when not sent), {kind: 'session', id, end: true}, {kind: 'front', id, win} and {kind: 'bar', tools}.
 * @param event       {data, origin, source} of the message event
 * @param frameWindow the contentWindow of the app's iframe the desk holds (the source must be exactly this window)
 * @param appOrigin   the origin of the address the window shows (never taken from the message)
 */
export function acceptOpen(event, frameWindow, appOrigin) {
  if (!event || !frameWindow || event.source !== frameWindow) return null;
  if (typeof appOrigin !== 'string' || appOrigin === '' || appOrigin === 'null' || event.origin !== appOrigin) return null;
  const data = event.data;
  if (!plain(data)) return null;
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
    return { kind: 'session', id: data.id, name: cutName(data.name), windows, pins };
  }
  if (data.t === 'base.desk.front') {
    if (!isId(data.id) || !isId(data.win)) return null;
    return { kind: 'front', id: data.id, win: data.win };
  }
  if (data.t === 'base.desk.bar') {
    const tools = cleanTools(data.tools);
    return tools ? { kind: 'bar', tools } : null;
  }
  return null;
}

// whether a path of this server may be shown as a window of its own place (the server refuses the same, DeskPlaces.OpenPath): it is decoded first, so %73ign-out is sign-out, and compared without case;
// not the desk itself, no //, backslash or control character, and no door or API by whole segment (/connect and /connect/x, not /connections)
export function placeAllowed(pathname, deskPath) {
  let p;
  try { p = decodeURIComponent(pathname); } catch { return false; }
  if (p.includes('//') || p.includes('\\') || /[\u0000-\u001f\u007f]/.test(p)) return false;
  p = p.toLowerCase();
  if (p.replace(/\/+$/, '') === String(deskPath).toLowerCase().replace(/\/+$/, '')) return false;
  return !/^\/(api|sign-in|sign-out|connect|oidc|\.well-known)(\/|$)/.test(p);
}
