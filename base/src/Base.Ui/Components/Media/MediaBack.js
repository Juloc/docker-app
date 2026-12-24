// The way back to the list a person came from (MediaHero.Back, <b-back>; the owner, 21 Dec: back always leads to the same list at the same place). base sends no referrer, so the pages remember it themselves: every page
// that loads this module (the media rows, the bar, the banner) and holds no <b-back> is a LIST, whatever it is (the library, the favourites, a medium, a search, the calendar): it keeps its own path and query in sessionStorage
// ("base.lists", the last 20, the newest at the end) with its entry in the tab's history and, when it is left, how far it was scrolled. A page with a <b-back> is a details page: its key gets the address of the list, so also a click
// with a modifier key opens the right one. A plain click goes back in the history to that very entry (the Navigation API; also over the player or another title in between), where the browser has no such API one step back when
// the list was the page before, else the address. A list opened again that way, or by the browser's own back, stands where it was: a long one loads its next rows (<b-pager>) until that place is there, and stops when the person scrolls.
// Without script, or when the page was opened from outside, the key follows the address the page wrote.
import { onPage } from './dom.js';

const KEY = 'base.lists', RETURN = 'base.return', MOST = 20;
const read = () => { try { const kept = JSON.parse(sessionStorage.getItem(KEY) ?? '[]'); return Array.isArray(kept) ? kept.filter((one) => typeof one?.at === 'string' && one.at.startsWith('/') && !one.at.startsWith('//')) : []; } catch { return []; } };
const write = (key, value) => { try { sessionStorage.setItem(key, JSON.stringify(value)); } catch { /* storage is off: the key follows its address */ } };
const address = (url) => { const u = new URL(url, location.origin); return u.origin === location.origin ? u.pathname + u.search : null; };
const isList = () => !document.querySelector('b-back');
let shown = null;          // the address of the list on the screen, null on a details page

function record(again = false) {      // again: the page itself came back from the browser's memory
  if (!isList()) { shown = null; document.querySelectorAll('b-back').forEach((back) => back.aim?.()); return; }
  const at = location.pathname + location.search, before = read().find((one) => one.at === at);
  if (shown === at && !again) return;
  shown = at;
  write(KEY, [...read().filter((one) => one.at !== at), { at, len: history.length, key: globalThis.navigation?.currentEntry?.key ?? null, y: before?.y ?? 0 }].slice(-MOST));
  const asked = sessionStorage.getItem(RETURN);
  sessionStorage.removeItem(RETURN);
  if (before?.y > 0 && (again || asked === JSON.stringify(at) || performance.getEntriesByType('navigation')[0]?.type === 'back_forward')) stand(before.y);
}

/** How far the list was scrolled, kept when it is left. */
function leave() {
  if (shown) write(KEY, read().map((one) => one.at === shown ? { ...one, y: Math.round(scrollY) } : one));
}

/** Brings the list back to the place it was left at; a longer one needs its next rows first. */
function stand(y) {
  let stop = false;
  const end = () => { stop = true; };
  for (const name of ['wheel', 'touchstart', 'keydown', 'pointerdown']) addEventListener(name, end, { once: true, passive: true });
  const until = Date.now() + 6000;
  const step = () => {
    if (stop) return;
    scrollTo({ top: y, behavior: 'instant' });
    if (Math.abs(scrollY - y) > 2 && Date.now() < until && document.querySelector('b-pager')) setTimeout(step, 120);
  };
  step();
}

/** The entry of this tab's history that is the newest list before this page; null when there is none or the browser cannot say. */
function entry(lists) {
  const all = globalThis.navigation?.entries?.(), now = globalThis.navigation?.currentEntry?.index ?? -1;
  if (!all) return null;
  for (let i = now - 1; i >= 0; i--) { const list = lists.find((one) => one.key === all[i].key); if (list) return list; }
  return null;
}

class BBack extends HTMLElement {
  #click = (event) => {
    if (event.defaultPrevented || event.button || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
    const link = event.target instanceof Element ? event.target.closest('a[href]') : null;
    if (!link) return;
    const lists = read(), to = entry(lists), last = lists.at(-1);
    write(RETURN, address(link.href));
    if (to) { event.preventDefault(); globalThis.navigation.traverseTo(to.key); }
    else if (!globalThis.navigation && last && last.at === address(link.href) && history.length === last.len + 1) { event.preventDefault(); history.back(); }
  };

  // on a phone the way back of the same page is the key of the bar (PageBody.HeadInPage): it leads to the same list the same way
  #bar = null;

  /** The address of the list, in place of the one the page wrote. */
  aim() {
    const lists = read(), at = (entry(lists) ?? lists.at(-1))?.at;
    if (at) for (const link of [this.querySelector('a[href]'), this.#bar]) link?.setAttribute('href', at);
  }

  connectedCallback() {
    this.addEventListener('click', this.#click);
    this.#bar = document.querySelector('.shell-head.has-back.own-heading > a.btn[href]:first-child');
    this.#bar?.addEventListener('click', this.#click);
    this.aim();
  }

  disconnectedCallback() {
    this.removeEventListener('click', this.#click);
    this.#bar?.removeEventListener('click', this.#click);
  }
}

customElements.define('b-back', BBack);
onPage(() => record());      // also after a soft page change (decision 880)
addEventListener('pageshow', (event) => { if (event.persisted) record(true); });
addEventListener('pagehide', leave);
document.addEventListener('click', leave, true);      // a soft page change hides no page: the place is kept with the click that leaves
