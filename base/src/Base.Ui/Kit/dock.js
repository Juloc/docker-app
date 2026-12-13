// The helper of an app that runs in a window of the hub's desk and may ask the desk for something (decisions 475 and 501; BaseAppOptions.Dock). The page loads it by itself when the app opted in and the hub may frame it.
//
//   baseDesk.open('/sessions/7', 'Session 7')   // asks the desk for another window of THIS app at that address (relative, or absolute at this app's origin); the desk brings one that shows it already to the front
//   baseDesk.title('Session 7 · build')         // sets the title of this window (the title bar and the taskbar's list of the app's windows); '' gives the app's name again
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

export const baseDock = {
  set() { /* superseded by baseDesk (decision 501): no pills any more */ },
  onPick() { return () => {}; },
};

window.baseDesk = baseDesk;
window.baseDock = baseDock;
