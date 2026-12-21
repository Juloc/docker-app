// The ONE connection a browser tab keeps to the server's live stream per address (a person may have only a few open: over plain HTTP/1.1 a browser allows six per origin, and a desk with many windows would use them all and hang every
// further request). subscribe(address, eventName, listener) returns the function that stops it; the connection opens with the first subscriber and closes with the last. The address must be of this origin; a browser without
// EventSource follows nothing and the page stays as the server wrote it.
// Sharing across frames: the topmost document of this origin in the tab (the desk's page; its windows are same-origin frames) exposes a small hub on its window under the fixed, non-enumerable name __baseStreams ({ v: 1, subscribe });
// a document inside such a frame subscribes there instead of opening its own EventSource, and takes its listeners away again when its page goes (pagehide; a page restored from the back/forward cache subscribes again). A listener of a
// frame that is gone throws when called: the hub catches that and drops it. Without a hub (the top is of another origin, or has not loaded this script, or the browser refuses access) the document opens its own, as a page alone does.
import { backoffMs, inDeskFrame } from './stream-plan.js';

const HUB = '__baseStreams';
const VERSION = 1;
const open = new Map();

// the connection of this document: one EventSource per address, listeners per event name; foreign listeners (from a frame) that throw are dropped
function local(address, eventName, listener, foreign) {
  const url = new URL(address, location.href);
  const key = url.href;
  let shared = open.get(key);
  if (!shared) {
    shared = { source: null, listeners: new Map(), handlers: new Map(), failures: 0, timer: null, closed: false };
    open.set(key, shared);
    connect(shared, url);
  }
  const mine = shared;
  let set = mine.listeners.get(eventName);
  if (!set) {
    set = new Set();
    mine.listeners.set(eventName, set);
    const live = set;
    const handler = (event) => {
      for (const each of [...live]) {
        try { each(event.data); } catch (error) {
          if (foreignListeners.has(each)) live.delete(each);                    // a window that is gone (whoever opened this event name first)
          else queueMicrotask(() => { throw error; });
        }
      }
    };
    mine.handlers.set(eventName, handler);
    mine.source?.addEventListener(eventName, handler);
  }
  set.add(listener);
  let done = false;
  return () => {
    if (done) return;
    done = true;
    set.delete(listener);
    foreign.delete(listener);
    for (const each of mine.listeners.values()) if (each.size) return;
    mine.closed = true;
    clearTimeout(mine.timer);
    mine.source?.close();
    if (open.get(key) === mine) open.delete(key);
  };
}

// opens the EventSource of a connection. A stream the server refuses (429, 401, a proxy's page) is CLOSED by the browser and never retried by it: it is opened again after a back-off (5 s up to 60 s, with jitter), and
// the document is never reloaded for it (a region still asks again by its own poll). A stream that merely dropped is retried by the browser itself.
function connect(shared, url) {
  if (shared.closed) return;
  const source = new EventSource(url);
  shared.source = source;
  for (const [name, handler] of shared.handlers) source.addEventListener(name, handler);
  source.addEventListener('open', () => { shared.failures = 0; });
  source.addEventListener('error', () => {
    if (source.readyState !== EventSource.CLOSED || shared.closed || shared.source !== source) return;
    source.close();
    shared.failures += 1;
    shared.timer = setTimeout(() => connect(shared, url), backoffMs(shared.failures));
  });
}

const foreignListeners = new Set();

// this window is the root when no ancestor of the same origin exists: the hub lives there
function rootOf() {
  let found = null;
  try {
    for (let w = window; w.parent !== w; w = w.parent) {
      if (w.parent.location.origin !== location.origin) break;                  // throws for another origin
      found = w.parent;
    }
  } catch { /* the rest is of another origin */ }
  return found;
}

if (typeof EventSource === 'function' && !rootOf() && !Object.getOwnPropertyDescriptor(window, HUB)) {
  Object.defineProperty(window, HUB, {
    value: Object.freeze({ v: VERSION, subscribe: (address, eventName, listener) => { foreignListeners.add(listener); return local(address, eventName, listener, foreignListeners); } }),
    enumerable: false, writable: false, configurable: false,
  });
}

function hubOf(root) {
  try {
    const hub = root[HUB];
    return hub && hub.v === VERSION && typeof hub.subscribe === 'function' ? hub : null;
  } catch { return null; }
}

// what this frame has subscribed in the hub, so that its page going away takes it all back
const held = new Set();
let hidden = false;
addEventListener('pagehide', () => { hidden = true; for (const each of held) { each.off?.(); each.off = null; } });
addEventListener('pageshow', (event) => {
  if (!event.persisted || !hidden) return;
  hidden = false;
  for (const each of held) each.attach();
});

/** True in a page that a desk shows in a frame of the same origin (the desk keeps the connection and shows the notices). */
export const framed = () => inDeskFrame(window);

export function subscribe(address, eventName, listener) {
  if (typeof EventSource !== 'function' || !address) return () => {};
  const url = new URL(address, location.href);
  if (url.origin !== location.origin) return () => {};                       // a stream of this server only
  const root = rootOf();
  if (!root) return local(url.href, eventName, listener, new Set());
  const record = { off: null, gone: false, attach: null };
  const own = () => local(url.href, eventName, listener, new Set());
  const attach = () => {
    if (record.off) return;
    const hub = hubOf(root);
    record.off = hub ? hub.subscribe(url.href, eventName, listener) : own();
  };
  record.attach = attach;
  held.add(record);
  let wait = null;
  // the root's scripts run before its DOMContentLoaded: a frame that is faster waits for it to find the hub
  let loading = false;
  try { loading = !hubOf(root) && root.document.readyState === 'loading'; } catch { /* no access */ }
  if (loading) {
    wait = () => { wait = null; if (!record.gone) attach(); };
    root.document.addEventListener('DOMContentLoaded', wait, { once: true });
  } else attach();
  return () => {
    if (record.gone) return;
    record.gone = true;
    held.delete(record);
    if (wait) { try { root.document.removeEventListener('DOMContentLoaded', wait); } catch { /* gone */ } }
    record.off?.();
    record.off = null;
  };
}
