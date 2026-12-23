// The helper of an app that runs in a window of the hub's desk and may ask the desk for something (decisions 475 and 501; BaseAppOptions.Dock). The page loads it by itself when the app opted in and the hub may frame it.
//
//   baseDesk.open('/sessions/7', 'Session 7')   // asks the desk for another window of THIS app at that address (relative, or absolute at this app's origin); the desk brings one that shows it already to the front
//   baseDesk.title('Session 7 · build')         // sets the title of this window (the title bar and the taskbar's list of the app's windows); '' gives the app's name again
//
// A program that shows sessions of other machines (the Remote app) tells the desk about them; the desk answers only after a hello, and says what it takes:
//   const off = baseDesk.on('hello', (m) => m.can)  // ['session', 'bar', 'launch']; also 'remote' ({action, session, id?, app?}), 'tool' ({id, x, w}) and 'blur' (this window is no longer the front one); returns the function that stops listening
//   baseDesk.hello()                               // a new page: the desk forgets what this window told before and answers 'hello'
//   baseDesk.session(id, name, windows, pins?)     // windows [{id, app, title, min}], pins [{app, title}] in their order; the taskbar shows them as this window's session <id>
//   baseDesk.forget(id)                            // the session ended
//   baseDesk.front(id, win)                        // the window <win> of session <id> is in front on its machine (taken only while this window is the desk's front one)
//   baseDesk.bar(tools)                            // the tools of this window's bar, drawn by the desk in the title bar; [] gives the plain title back
// What comes back is taken only from window.parent at the desk origin and with the fixed shapes below; anything else is dropped. The desk binds a session to the window that told it,
// and asks only that window; the program still checks that an ask is for its current session and a window it told last (no action on a machine it no longer shows).
//
// Both post to window.parent ONLY, with the target origin of the desk, never a wildcard: the browser then delivers the message to nobody else. The desk origin is the one meta element the SERVER wrote from the hub the app
// is connected to (the same origin it allows in frame-ancestors); document.referrer is empty here (the desk frames with no-referrer) and location.ancestorOrigins does not exist in every browser, so neither is used. Nothing is
// sent when the page is not framed or has no desk origin. The desk takes the message only from this window's own frame and at this app's exact origin (DeskOpenFilter.js), and only an address of this app's origin; the same limits
// are applied here (a title of 120 characters at most), so a message the desk would drop is not sent.
//
// baseDock.set and baseDock.onPick (decision 475: pills in the dock) stay as harmless no-ops: the desk no longer draws pills, the sessions of an app are windows of the taskbar now. This is a breaking change for an app that showed pills.
const meta = document.querySelector('meta[name="base-desk"]');
const desk = (() => {
  try { const o = new URL(meta?.content ?? '').origin; return o === meta.content && /^https?:$/.test(new URL(o).protocol) ? o : ''; } catch { return ''; }
})();
const framed = window.parent !== window && desk !== '';

const MAX_TITLE = 120, MAX_URL = 2000;
const cutTitle = (s) => { if (s.length > 4 * MAX_TITLE) s = s.slice(0, 4 * MAX_TITLE); const c = Array.from(s.trim()); return c.length > MAX_TITLE ? c.slice(0, MAX_TITLE).join('') : s.trim(); };

const send = (message) => {
  if (!framed) return false;
  try { window.parent.postMessage(message, desk); return true; } catch { return false; }      // not clonable: nothing is sent
};

export const baseDesk = {
  /** asks the desk for a window of this app at <url> (an address of this app's origin) */
  open(url, title) {
    if (typeof url !== 'string' || url === '' || url.length > MAX_URL) return false;
    let u;
    try { u = new URL(url, location.href); } catch { return false; }
    if (u.origin !== location.origin) return false;      // the desk takes only this app's own origin
    const message = { t: 'base.desk.open', url: u.href };
    if (typeof title === 'string') message.title = cutTitle(title);
    return send(message);
  },
  /** sets the title of this window */
  title(text) { return typeof text === 'string' && send({ t: 'base.desk.title', title: cutTitle(text) }); },
};

const plain = (v) => v !== null && typeof v === 'object' && !Array.isArray(v) && (Object.getPrototypeOf(v) === Object.prototype || Object.getPrototypeOf(v) === null);
const ID = /^[A-Za-z0-9._:-]{1,64}$/, TOOL = /^[a-z0-9-]{1,32}$/;
const ACTIONS = ['activate', 'minimise', 'close', 'launch'];

/** what the desk sent, as the listener gets it, or null (dropped): a fixed shape per type */
export function fromDesk(data) {
  if (!plain(data)) return null;
  if (data.t === 'base.desk.hello') return Array.isArray(data.can) ? { type: 'hello', can: data.can.filter((x) => typeof x === 'string' && /^[a-z]{1,16}$/.test(x)).slice(0, 8) } : null;
  if (data.t === 'base.desk.remote') {
    if (!ACTIONS.includes(data.action) || typeof data.session !== 'string' || !ID.test(data.session)) return null;
    const m = { type: 'remote', action: data.action, session: data.session };
    if (data.id !== undefined) { if (typeof data.id !== 'string' || !ID.test(data.id)) return null; m.id = data.id; }
    if (data.app !== undefined) { if (typeof data.app !== 'string' || !ID.test(data.app)) return null; m.app = data.app; }
    return m;
  }
  if (data.t === 'base.desk.blur') return { type: 'blur' };
  if (data.t === 'base.desk.tool') {
    if (typeof data.id !== 'string' || !TOOL.test(data.id) || !Number.isFinite(data.x) || !Number.isFinite(data.w)) return null;
    return { type: 'tool', id: data.id, x: data.x, w: data.w };
  }
  return null;
}

const listeners = { hello: new Set(), remote: new Set(), tool: new Set(), blur: new Set() };
if (framed) {
  addEventListener('message', (e) => {
    if (e.source !== window.parent || e.origin !== desk) return;      // only the desk that frames this page, at the origin the server named
    const m = fromDesk(e.data);
    if (!m) return;
    for (const fn of listeners[m.type]) { try { fn(m); } catch { /* one listener does not stop the others */ } }
  });
}

Object.assign(baseDesk, {
  on(type, fn) { if (!listeners[type] || typeof fn !== 'function') return () => {}; listeners[type].add(fn); return () => listeners[type].delete(fn); },
  hello() { return send({ t: 'base.desk.hello' }); },
  session(id, name, windows, pins) { const m = { t: 'base.desk.session', id, name: typeof name === 'string' ? cutTitle(name) : '', windows }; if (pins !== undefined) m.pins = pins; return send(m); },
  forget(id) { return send({ t: 'base.desk.session', id, end: true }); },
  front(id, win) { return send({ t: 'base.desk.front', id, win }); },
  bar(tools) { return send({ t: 'base.desk.bar', tools }); },
});

export const baseDock = {
  set() { /* superseded by baseDesk (decision 501): no pills any more */ },
  onPick() { return () => {}; },
};

window.baseDesk = baseDesk;
window.baseDock = baseDock;
