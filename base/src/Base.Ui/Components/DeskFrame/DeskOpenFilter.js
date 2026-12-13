// What the desk accepts from an app's window when the app asks for a window or sets its title (decision 501, SEC-05): ONE pure function, no DOM, so a test can run it in node. A message counts only when ALL of this holds: it comes from the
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

/**
 * What the desk may do for this message, or null (drop it): {kind: 'open', url, title} or {kind: 'title', title}.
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
