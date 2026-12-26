// What stream.js, Notify.js and JobPanel.js decide without a page (run in node by tests/Base.Tests/js/stream-plan.test.mjs). No DOM here.
// A refused or broken stream never reloads the document: the page keeps working (a region still asks again on its own poll) and the stream is opened again later with a back-off.
export const BACKOFF_FIRST_MS = 5000;
export const BACKOFF_MAX_MS = 60000;

/** How long to wait before the next try after <paramref name="attempt"/> failures in a row (1 = the first): 5 s, 10 s, 20 s, 40 s, then 60 s, each stretched by up to a quarter by <paramref name="random"/> (0..1) so windows do not come back together; a Retry-After the server sent (seconds) is a floor. */
export function backoffMs(attempt, random = Math.random(), retryAfterSeconds = 0) {
  const n = Math.max(1, Math.floor(Number(attempt) || 1));
  const base = Math.min(BACKOFF_MAX_MS, BACKOFF_FIRST_MS * 2 ** (n - 1));
  const floor = Math.min(BACKOFF_MAX_MS, Math.max(0, Number(retryAfterSeconds) || 0) * 1000);
  const r = Math.min(1, Math.max(0, Number(random) || 0));
  return Math.round(Math.max(base, floor) * (1 + 0.25 * r));
}

export const RELOAD_AGAIN_MS = 60000;

/** The page reloads for a job once: true the first time for this key (remembered in <paramref name="store"/>, a sessionStorage), false for the same key within a minute (a later run of the same panel may reload again, a loop never gets faster than that). A store that cannot be used says false: no reload is better than a loop. */
export function reloadOnce(store, key, now = Date.now()) {
  const name = 'base.job.reloaded:' + String(key);
  try {
    const at = Number(store.getItem(name));
    if (at && now - at < RELOAD_AGAIN_MS) return false;
    store.setItem(name, String(now));
    return true;
  } catch { return false; }
}

/** The job of this key is seen running: it is a new run, so its end is shown again, however soon after the last one. */
export function runsAgain(store, key) {
  try { store.removeItem('base.job.reloaded:' + String(key)); } catch { /* no storage: nothing is remembered */ }
}

/** A page shown in a frame of a desk of the same origin: the desk shows the notices and keeps the connection, so the page opens no bell stream of its own. <paramref name="win"/> is the window of the page. */
export function inDeskFrame(win) {
  try {
    return win.parent !== win && win.parent.location.origin === win.location.origin;
  } catch { return false; }          // a parent of another origin throws: not a desk of ours
}
