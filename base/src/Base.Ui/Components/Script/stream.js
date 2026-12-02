// The ONE connection a page keeps to the server's live stream per address (a person may have only a few open, and a feed and the regions of a page follow the same stream). subscribe(address, eventName, listener)
// returns the function that stops it; the connection opens with the first subscriber and closes with the last. The address must be of this origin; a browser without EventSource follows nothing and the page stays as the server wrote it.
const open = new Map();

export function subscribe(address, eventName, listener) {
  if (typeof EventSource !== 'function' || !address) return () => {};
  const url = new URL(address, location.href);
  if (url.origin !== location.origin) return () => {};                       // a stream of this server only
  const key = url.href;
  let shared = open.get(key);
  if (!shared) {
    shared = { source: new EventSource(url), listeners: new Map() };
    open.set(key, shared);
  }
  let set = shared.listeners.get(eventName);
  if (!set) {
    set = new Set();
    shared.listeners.set(eventName, set);
    shared.source.addEventListener(eventName, (event) => { for (const each of [...set]) each(event.data); });
  }
  set.add(listener);
  return () => {
    set.delete(listener);
    for (const each of shared.listeners.values()) if (each.size) return;
    shared.source.close();
    open.delete(key);
  };
}
