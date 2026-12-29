// The helper of an app that runs in a window of the hub's desk and may ask the desk for something (decisions 475 and 501; BaseAppOptions.Dock). The page loads it by itself when the app opted in and the hub may frame it.
//
//   baseDesk.open('/sessions/7', 'Session 7')   // asks the desk for another window of THIS app at that address (relative, or absolute at this app's origin); the desk brings one that shows it already to the front
//   baseDesk.title('Session 7 · build')         // sets the title of this window (the title bar and the taskbar's list of the app's windows); '' gives the app's name again
//
// A program that shows sessions of other machines (the Remote app) tells the desk about them; the desk answers only after a hello, and says what it takes:
//   const off = baseDesk.on('hello', (m) => m.can)  // ['session', 'bar', 'launch', 'groups', 'title', 'tray', 'meter', 'give', 'sizing']; also 'sizing' ({on}: the person drags an edge of this window, true at the start, false at the end), 'remote' ({action, session, id?, app?, on?, apps?}: activate, minimise, close, launch (app), pin (app, on), order (apps), end, again (a second session), cad (Ctrl+Alt+Del)), 'tool' ({id, x, w}), 'keys' ({locked}: whether the desk holds them now) and 'blur' (this window is no longer the front one); returns the function that stops listening
//   baseDesk.hello()                               // a new page: the desk forgets what this window told before and answers 'hello'
//   baseDesk.session(id, name, windows, pins?, more?) // windows [{id, app, title, min}] (empty: the session lives, only its mark shows), pins [{app, title}] in their order; the taskbar shows the session as a group of its own. <more> (decision 969):
//                                                  //   path: where the session opens again in this app (starts with "/", for pinning); mark: {colour: 0..9, label: at most 2 characters, kind: 'desktop' | 'terminal'};
//                                                  //   programs: at most 80 {app, name, icon?}, icon only "data:image/png;base64,..." up to 16 KB
//   baseDesk.forget(id)                            // the session ended
//   baseDesk.front(id, win)                        // the window <win> of session <id> is in front on its machine (taken only while this window is the desk's front one)
//   baseDesk.keys(all)                             // true: this program wants ALL keys (a remote computer), also Ctrl+W, Alt+Tab, the Windows key and Esc; the desk holds them for it while its window is in front and in full screen, false gives them back
//   baseDesk.back(can)                             // back means back (decision 1061, Return.js): whether this page can go back; the desk may answer on('back') (go back now) and on('backbar') (the desk draws the arrow, the page hides its own). Never an address
// An app without BaseAppOptions.Dock has only baseDesk.back and baseDesk.on('back' | 'backbar') (decision 1069), and only on a page in the hub's frame.
//   baseDesk.bar(tools)                            // the tools of this window's bar, drawn by the desk in the title bar (fields: DeskOpenFilter.js cleanTools); [] gives the plain title back
// What comes back is taken only from window.parent at the desk origin and with the fixed shapes below; anything else is dropped. The desk binds a session to the window that told it,
// and asks only that window; the program still checks that an ask is for its current session and a window it told last (no action on a machine it no longer shows).
//
// Both post to window.parent ONLY, with the target origin of the desk, never a wildcard: the browser then delivers the message to nobody else. The desk origin is the one meta element the SERVER wrote from the hub the app
// is connected to (the same origin it allows in frame-ancestors); document.referrer is empty here (the desk frames with no-referrer) and location.ancestorOrigins does not exist in every browser, so neither is used. Nothing is
// In the phone shell's frame the page also says where it stands ({t: "base.desk.at", url}, also without the dock; decision 1132), so that a reload of the desk brings it back.
// sent when the page is not framed or has no desk origin. The desk takes the message only from this window's own frame and at this app's exact origin (DeskOpenFilter.js), and only an address of this app's origin; the same limits
// are applied here (a title of 120 characters at most), so a message the desk would drop is not sent.
//
// baseDock.set and baseDock.onPick (decision 475: pills in the dock) stay as harmless no-ops: the desk no longer draws pills, the sessions of an app are windows of the taskbar now. This is a breaking change for an app that showed pills.
const meta = document.querySelector('meta[name="base-desk"]');
const desk = (() => {
  try { const o = new URL(meta?.content ?? '').origin; return o === meta.content && /^https?:$/.test(new URL(o).protocol) ? o : ''; } catch { return ''; }
})();
const framed = window.parent !== window && desk !== '';
// an app without BaseAppOptions.Dock takes part for the arrow of the title bar alone (decision 1069): the server says so in the same element; then nothing else is offered, sent or heard
const backOnly = meta?.getAttribute?.('data-only') === 'back';
const BACK_TYPES = ['back', 'backbar'];

const MAX_TITLE = 120, MAX_URL = 2000;
const cutTitle = (s) => { if (s.length > 4 * MAX_TITLE) s = s.slice(0, 4 * MAX_TITLE); const c = Array.from(s.trim()); return c.length > MAX_TITLE ? c.slice(0, MAX_TITLE).join('') : s.trim(); };

const send = (message) => {
  if (!framed) return false;
  try { window.parent.postMessage(message, desk); return true; } catch { return false; }      // not clonable: nothing is sent
};

export const baseDesk = {
  /** asks the desk for a window of this app at <url> (an address of this app's origin). False on a phone, whose shell shows one screen: the page then follows its own link in this frame, and Back leads to where it was */
  open(url, title) {
    if (window.name === 'b-phone-shell') return false;      // the shell's name for its frames (PhoneBack.js)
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
const ACTIONS = ['activate', 'minimise', 'close', 'launch', 'pin', 'order', 'end', 'again', 'cad'];

/** what the desk sent, as the listener gets it, or null (dropped): a fixed shape per type */
export function fromDesk(data) {
  if (!plain(data)) return null;
  if (data.t === 'base.desk.hello') return Array.isArray(data.can) ? { type: 'hello', can: data.can.filter((x) => typeof x === 'string' && /^[a-z]{1,16}$/.test(x)).slice(0, 32) } : null;
  if (data.t === 'base.desk.remote') {
    if (!ACTIONS.includes(data.action) || typeof data.session !== 'string' || !ID.test(data.session)) return null;
    const m = { type: 'remote', action: data.action, session: data.session };
    if (data.id !== undefined) { if (typeof data.id !== 'string' || !ID.test(data.id)) return null; m.id = data.id; }
    if (data.app !== undefined) { if (typeof data.app !== 'string' || !ID.test(data.app)) return null; m.app = data.app; }
    if (data.on !== undefined) { if (typeof data.on !== 'boolean') return null; m.on = data.on; }
    if (data.apps !== undefined) { if (!Array.isArray(data.apps) || data.apps.length > 80 || !data.apps.every((a) => typeof a === 'string' && ID.test(a))) return null; m.apps = [...data.apps]; }
    return m;
  }
  if (data.t === 'base.desk.back' || data.t === 'base.desk.backbar') return Object.keys(data).length === 1 ? { type: data.t.slice('base.desk.'.length) } : null;
  if (data.t === 'base.desk.blur') return { type: 'blur' };
  if (data.t === 'base.desk.look') return Object.keys(data).length === 1 ? { type: 'look' } : null;
  if (data.t === 'base.desk.nozoom') return { type: 'nozoom' };
  if (data.t === 'base.desk.sizing') return typeof data.on === 'boolean' ? { type: 'sizing', on: data.on } : null;
  if (data.t === 'base.desk.keys') return typeof data.locked === 'boolean' ? { type: 'keys', locked: data.locked } : null;
  if (data.t === 'base.desk.tool') {
    if (typeof data.id !== 'string' || !TOOL.test(data.id) || !Number.isFinite(data.x) || !Number.isFinite(data.w)) return null;
    return { type: 'tool', id: data.id, x: data.x, w: data.w };
  }
  return null;
}

const listeners = { hello: new Set(), remote: new Set(), tool: new Set(), blur: new Set(), keys: new Set(), sizing: new Set(), back: new Set(), backbar: new Set() };
// the desk behaves like an installed app and asks the same of its programs (decision 996): no zoom here either, but selecting stays as this app has it. The stylesheet goes first, so its layer is the lowest.
function noZoom() {
  const root = document.documentElement;
  if (root.classList.contains('app-touch') || root.classList.contains('app-nozoom')) return;
  root.classList.add('app-nozoom');
  const link = document.createElement('link');
  link.rel = 'stylesheet';
  link.href = new URL('./c/AppTouch.css', import.meta.url).href;
  const script = document.createElement('script');
  script.type = 'module';
  script.src = new URL('./c/AppTouch.js', import.meta.url).href;
  document.head.prepend(link);
  document.head.append(script);
}

let allKeys = false;       // what this page said last with baseDesk.keys
if (framed) {
  addEventListener('message', (e) => {
    if (e.source !== window.parent || e.origin !== desk) return;      // only the desk that frames this page, at the origin the server named
    const m = fromDesk(e.data);
    // the person changed something at the desk's server that this page may take from it (decision 1138, LookSync.js): every program looks, with the dock or without
    if (m?.type === 'look') { import(new URL('./c/LookSync.js', import.meta.url).href).then((look) => look.lookAgain()).catch(() => {}); return; }
    if (!m || (backOnly && !BACK_TYPES.includes(m.type))) return;
    if (m.type === 'nozoom') { noZoom(); return; }
    for (const fn of listeners[m.type]) { try { fn(m); } catch { /* one listener does not stop the others */ } }
  });
  addEventListener('load', () => { if (allKeys) baseDesk.keys(true); });          // the desk forgets the wish of a window whose page loads, so one said before that is said again
}

// The phone shell's frame (decision 1132, the name is PhoneBack.js's): the desk hears where this page stands, so that its reload brings this page back, and a pull down reloads this page alone (FramePull.js)
if (framed && window.name === 'b-phone-shell') {
  const at = () => { if (location.href.length <= MAX_URL) send({ t: 'base.desk.at', url: location.href }); };
  at();
  addEventListener('pageshow', at);
  window.navigation?.addEventListener('currententrychange', at);
  const script = document.createElement('script');
  script.type = 'module';
  script.src = new URL('./c/FramePull.js', import.meta.url).href;
  document.head.append(script);
}

Object.assign(baseDesk, {
  on(type, fn) { if (!listeners[type] || typeof fn !== 'function') return () => {}; listeners[type].add(fn); return () => listeners[type].delete(fn); },
  hello() { return send({ t: 'base.desk.hello' }); },
  session(id, name, windows, pins, more) {
    const m = { t: 'base.desk.session', id, name: typeof name === 'string' ? cutTitle(name) : '', windows };
    if (pins !== undefined) m.pins = pins;
    for (const k of ['path', 'mark', 'programs']) if (more?.[k] !== undefined) m[k] = more[k];
    return send(m);
  },
  forget(id) { return send({ t: 'base.desk.session', id, end: true }); },
  front(id, win) { return send({ t: 'base.desk.front', id, win }); },
  keys(all) { if (typeof all !== 'boolean') return false; allKeys = all; return send({ t: 'base.desk.keys', all }); },
  bar(tools) { return send({ t: 'base.desk.bar', tools }); },
  back(can) { return typeof can === 'boolean' && send({ t: 'base.desk.back', can }); },
});

export const baseDock = {
  set() { /* superseded by baseDesk (decision 501): no pills any more */ },
  onPick() { return () => {}; },
};

window.baseDesk = !backOnly ? baseDesk : Object.freeze({
  back: baseDesk.back,
  on: (type, fn) => (BACK_TYPES.includes(type) ? baseDesk.on(type, fn) : () => {}),
});
if (!backOnly) window.baseDock = baseDock;
