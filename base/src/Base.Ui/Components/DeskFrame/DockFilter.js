// What the desk accepts from an app's window for its dock (decision 475, SEC-05): ONE pure function, no DOM, so a test can run it in node. A message counts only when ALL of this holds: it comes from the window of the
// frame that belongs to the app (event.source), from exactly the origin of that app (event.origin), the app opted in (data-dock, from its manifest), the shape is {t: "base.dock", items: [...]} with at most MAX_ITEMS plain objects
// of the fixed shape, and every item is valid. Anything else gives null and the desk drops it silently. The result holds only what the desk may draw: text (never markup, the desk sets textContent) and, at most, one small PNG as a data address.
export const MAX_ITEMS = 50;
export const MAX_TITLE = 80;
export const MAX_ICON = 16 * 1024;      // characters of the whole data address
const ID = /^[A-Za-z0-9_.:-]{1,64}$/;
const PNG_PREFIX = 'data:image/png;base64,';
const BASE64 = /^[A-Za-z0-9+/]+={0,2}$/;
const PNG_MAGIC = 'iVBORw0KGgo';       // the eight signature bytes of a PNG, in base64

const plain = (v) => {
  if (v === null || typeof v !== 'object' || Array.isArray(v)) return false;
  const p = Object.getPrototypeOf(v);
  return p === Object.prototype || p === null;
};

/** the icon of an item when it is a small PNG as a data address; anything else is null (the item stays, without icon) */
export function cleanIcon(v) {
  if (typeof v !== 'string' || v.length > MAX_ICON || !v.startsWith(PNG_PREFIX)) return null;
  const rest = v.slice(PNG_PREFIX.length);
  if (rest.length === 0 || rest.length % 4 !== 0 || !BASE64.test(rest) || !rest.startsWith(PNG_MAGIC)) return null;
  return v;
}

/** the title cut to MAX_TITLE characters (not in the middle of a character); a string over 4 * MAX_TITLE units is cut first, so its length costs nothing */
export function cutTitle(s) {
  if (s.length > 4 * MAX_TITLE) s = s.slice(0, 4 * MAX_TITLE);      // before Array.from: a huge string is never walked whole (a character takes at most two units)
  const chars = Array.from(s);
  return chars.length > MAX_TITLE ? chars.slice(0, MAX_TITLE).join('') : s;
}

/** one item, or null when it is not valid */
export function cleanItem(item) {
  if (!plain(item)) return null;
  const { id, title, active, count, icon } = item;
  if (typeof id !== 'string' || !ID.test(id)) return null;
  if (typeof title !== 'string') return null;
  if (typeof active !== 'boolean') return null;
  if (count !== undefined && !(Number.isInteger(count) && count >= 0 && count <= 99)) return null;
  const clean = { id, title: cutTitle(title), active };
  if (count !== undefined) clean.count = count;
  const png = cleanIcon(icon);
  if (png) clean.icon = png;
  return clean;
}

/**
 * The items the desk may draw for this message, or null (drop it).
 * @param event      {data, origin, source} of the message event
 * @param frameWindow the contentWindow of the app's iframe the desk holds (the source must be exactly this window)
 * @param appOrigin  the origin of the address the window shows (never taken from the message)
 * @param optedIn    the window carries data-dock
 */
export function acceptDock(event, frameWindow, appOrigin, optedIn) {
  if (!optedIn || !event || !frameWindow || event.source !== frameWindow) return null;
  if (typeof appOrigin !== 'string' || appOrigin === '' || appOrigin === 'null' || event.origin !== appOrigin) return null;
  const data = event.data;
  if (!plain(data) || data.t !== 'base.dock' || !Array.isArray(data.items) || data.items.length > MAX_ITEMS) return null;
  const items = [];
  const seen = new Set();
  for (const raw of data.items) {
    const item = cleanItem(raw);
    if (!item || seen.has(item.id)) return null;      // one bad item drops the message: a half list would lie about the windows
    seen.add(item.id);
    items.push(item);
  }
  return items;
}
