// The way back of a details banner (MediaHero.Back, <b-back>). base sends no referrer, so the pages remember where the person was themselves: every page that loads this module (the media rows, the bar and the banner)
// writes its own path and query into sessionStorage ("base.here", with the length of the history at that moment) and keeps the one before it ("base.prev"). When the person comes to the banner's page from the address the
// pill leads to (the same path and query, the hash ignored) in ONE step of the history (the length grew by one: no page without this module in between), a plain click goes back in the history, so the list shows as it was, at the
// same scroll place. In every other case, and with a modifier key, the pill follows its address as a link does (it works without script).
import { onPage } from './dom.js';

const KEY_HERE = 'base.here', KEY_PREV = 'base.prev';
const read = (key) => { try { return JSON.parse(sessionStorage.getItem(key) ?? 'null'); } catch { return null; } };
const write = (key, value) => { try { sessionStorage.setItem(key, JSON.stringify(value)); } catch { /* storage is off: the pill follows its address */ } };
const address = (url) => { const u = new URL(url, location.origin); return u.origin === location.origin ? u.pathname + u.search : null; };

function record() {
  const at = location.pathname + location.search;
  const here = read(KEY_HERE);
  if (here && here.at !== at) write(KEY_PREV, here);        // a reload keeps the page before it
  write(KEY_HERE, { at, len: history.length });
}

onPage(record);      // also after a soft page change (decision 880)
addEventListener('pageshow', (event) => { if (event.persisted) record(); });

class BBack extends HTMLElement {
  #click = (event) => {
    if (event.defaultPrevented || event.button || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
    const link = event.target instanceof Element ? event.target.closest('a[href]') : null;
    if (!link) return;
    const prev = read(KEY_PREV), here = read(KEY_HERE);
    if (prev && here && history.length > 1 && prev.at === address(link.href) && here.len === prev.len + 1) { event.preventDefault(); history.back(); }
  };

  connectedCallback() { this.addEventListener('click', this.#click); }

  disconnectedCallback() { this.removeEventListener('click', this.#click); }
}

customElements.define('b-back', BBack);
