// The helper of an app that shows sub-items as pills in the dock of the hub's desk (decision 475; BaseAppOptions.Dock). The page loads it by itself when the app opted in and the hub may frame it.
//
//   baseDock.set([{ id: 'w1', title: 'Terminal', active: true, count: 2, icon: 'data:image/png;base64,...' }])   // replaces the pills; [] removes them
//   baseDock.onPick((id) => ...)                                                                              // the person clicked a pill; returns a function that stops listening
//
// It posts to window.parent ONLY, with the target origin of the desk, never a wildcard: the browser then delivers the message to nobody else. The desk origin is the one meta element the SERVER wrote from the hub the app
// is connected to (the same origin it allows in frame-ancestors); document.referrer is empty here (the desk frames with no-referrer) and location.ancestorOrigins does not exist in every browser, so neither is used. Nothing is
// sent, and nothing heard, when the page is not framed or has no desk origin. Messages are taken only from the parent window at exactly that origin.
const meta = document.querySelector('meta[name="base-desk"]');
const desk = (() => {
  try { const o = new URL(meta?.content ?? '').origin; return o === meta.content && /^https?:$/.test(new URL(o).protocol) ? o : ''; } catch { return ''; }
})();
const framed = window.parent !== window && desk !== '';
const picks = new Set();
let last = null;      // the items as last set (null: none yet)

// The same limits the desk applies (DockFilter.js, decision 475): the desk drops a whole message for one bad item, so the helper keeps only items the desk takes: a valid id, no duplicate id, a count of 0 to 99, a title of at most 80 characters, at most 50 items.
const ID = /^[A-Za-z0-9_.:-]{1,64}$/;
const MAX_ITEMS = 50, MAX_TITLE = 80;
const cutTitle = (s) => { if (s.length > 4 * MAX_TITLE) s = s.slice(0, 4 * MAX_TITLE); const c = Array.from(s); return c.length > MAX_TITLE ? c.slice(0, MAX_TITLE).join('') : s; };

const clean = (item) => {
  const id = item?.id;
  if (typeof id !== 'string' || !ID.test(id)) return null;
  const o = { id, title: cutTitle(String(item?.title ?? '')), active: item?.active === true };
  if (Number.isInteger(item?.count)) o.count = Math.min(99, Math.max(0, item.count));
  if (typeof item?.icon === 'string') o.icon = item.icon;
  return o;
};

const cleanAll = (items) => {
  const seen = new Set(), out = [];
  for (const item of items) {
    const o = clean(item);
    if (!o || seen.has(o.id)) continue;
    seen.add(o.id); out.push(o);
    if (out.length === MAX_ITEMS) break;
  }
  return out;
};

const send = () => {
  if (!framed || last === null) return;
  try { window.parent.postMessage({ t: 'base.dock', items: last }, desk); } catch { /* not clonable: nothing is sent */ }
};

export const baseDock = {
  set(items) { last = Array.isArray(items) ? cleanAll(items) : []; send(); },
  onPick(fn) { if (typeof fn !== 'function') return () => {}; picks.add(fn); return () => picks.delete(fn); },
};

if (framed) {
  addEventListener('message', (e) => {
    if (e.source !== window.parent || e.origin !== desk) return;
    const d = e.data;
    if (d === null || typeof d !== 'object') return;
    if (d.t === 'base.dock.hello') send();         // the desk's frame loaded: say again what is shown
    else if (d.t === 'base.dock.pick' && typeof d.id === 'string') for (const fn of [...picks]) { try { fn(d.id); } catch { /* one listener's mistake does not stop the others */ } }
  });
}

window.baseDock = baseDock;
