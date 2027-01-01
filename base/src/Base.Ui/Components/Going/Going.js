// <b-going> (decision 1176): a thin bar at the top while the next page loads, where the browser has no loading sign of its own: a page in a frame (window.parent) or an installed app. It only watches the navigation and
// sets attributes: it changes no page and takes no navigation over (UI-32; b-softnav, the one part that does, is not touched). Without the Navigation API there is nothing. Nothing is shown for the first 120 ms.
// Ended by: pagehide, pageshow (back from the browser's memory), navigatesuccess (a soft change), navigateerror and the abort of the navigation (cancelled, "stay" at a question, stop). A file to save and a 204
// are told by no event of the browser: a link that saves a file has the plain `download` attribute (the browser then says so and no bar starts), and for everything else the bar ends after 20 s. That is the whole rule.

const SHOW_AFTER = 120;
const GIVE_UP = 20_000;
const APP_WINDOW = '(display-mode: standalone), (display-mode: minimal-ui), (display-mode: fullscreen)';

/** Whether a navigation gets the bar: another document of a web address, in a frame or an installed app; not a hash change, not the page's own change of the address, not a download. */
export function counts({ framed, installed, hashChange, sameDocument, download, url }) {
  if (!framed && !installed) return false;
  if (hashChange || sameDocument || (download !== null && download !== undefined)) return false;
  return /^https?:/i.test(url ?? '');
}

let end = () => {};         // of the navigation that is shown now

function begin(event) {
  end();
  const root = document.documentElement;
  const pressed = event.sourceElement?.closest?.('a[href], area[href], button, [role="button"]') ?? event.sourceElement;
  const done = new AbortController();
  end = () => {
    end = () => {};
    done.abort();
    clearTimeout(show);
    clearTimeout(cap);
    root.removeAttribute('data-going');
    pressed?.removeAttribute?.('data-going');
  };
  const show = setTimeout(() => {
    if (event.defaultPrevented) end(); else root.setAttribute('data-going', 'on');
  }, SHOW_AFTER);
  const cap = setTimeout(() => end(), GIVE_UP);
  pressed?.setAttribute?.('data-going', '');
  event.signal.addEventListener('abort', () => end(), { signal: done.signal });
}

function onNavigate(event) {
  const wanted = counts({
    framed: window.parent !== window, installed: matchMedia(APP_WINDOW).matches, hashChange: event.hashChange,
    sameDocument: event.destination.sameDocument, download: event.downloadRequest, url: event.destination.url,
  });
  if (wanted && !event.defaultPrevented) begin(event);
}

let listening = false;

if (typeof customElements !== 'undefined') {
  customElements.define('b-going', class extends HTMLElement {
    connectedCallback() {
      if (listening || !window.navigation) return;
      listening = true;
      navigation.addEventListener('navigate', onNavigate);
      for (const type of ['navigatesuccess', 'navigateerror']) navigation.addEventListener(type, () => end());
      for (const type of ['pagehide', 'pageshow']) addEventListener(type, () => end());
    }
  });
}
