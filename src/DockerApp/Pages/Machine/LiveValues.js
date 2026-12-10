// Value-only live updates of the containers and stacks lists (stopgap: belongs in base (CODE-07); decision 85). The page wrote every changing value inside <span data-live="row:column">. When the machine stream names this list's
// region, the small part at data-src is asked (same filter as the page) and the children of a span are replaced ONLY when its value differs. Nothing else is touched, so ticks, the typed search, the sort, the open stacks and the
// scroll stay. When the rows differ (one came, one went) nothing is redrawn: the notice "list changed, reload" is shown. Without script the page is the state the server wrote. No text of ours lives here (I18N-01).
import { fragment } from '../c/dom.js';
import { subscribe } from '../c/stream.js';

const LIMIT_MS = 20000;

function follow(feed) {
  let run = null;
  let again = false;

  const cells = (root) => {
    const map = new Map();
    for (const el of root.querySelectorAll('[data-live]')) {
      const key = el.dataset.live;
      if (!map.has(key)) map.set(key, []);
      map.get(key).push(el);
    }
    return map;
  };

  const put = (next) => {
    const now = cells(document);
    const incoming = cells(next);
    const same = incoming.size === now.size && [...incoming.keys()].every((key) => now.has(key));
    feed.classList.toggle('on', !same);
    if (!same) return;
    for (const [key, spans] of now) {
      const fresh = incoming.get(key)[0];
      for (const span of spans) {
        const a = [...span.childNodes];
        const b = [...fresh.childNodes];
        if (a.length === b.length && a.every((node, i) => node.isEqualNode(b[i]))) continue;
        span.replaceChildren(...b.map((node) => node.cloneNode(true)));
        span.classList.add('flash');
        span.addEventListener('animationend', () => span.classList.remove('flash'), { once: true });
      }
    }
  };

  const ask = async () => {
    if (run) { again = true; return; }
    const control = new AbortController();
    run = control;
    try {
      const address = new URL(feed.dataset.src, location.href);
      if (address.origin !== location.origin) throw new Error('a part comes from this server only');
      const answer = await fetch(address, {
        credentials: 'same-origin',
        headers: { 'X-Base-Part': '1', Accept: 'text/html' },
        signal: AbortSignal.any([control.signal, AbortSignal.timeout(LIMIT_MS)]),
      });
      if (!answer.ok) throw new Error('status ' + answer.status);
      const markup = await answer.text();
      if (run === control) put(fragment(markup));
    } catch (error) {
      /* the values stay as they are; the next event asks again */
    } finally {
      if (run === control) {
        run = null;
        if (again) { again = false; ask(); }
      }
    }
  };

  subscribe(feed.dataset.stream, 'region', (data) => { if (String(data).trim() === feed.dataset.region) ask(); });
}

for (const feed of document.querySelectorAll('[data-live-feed]')) follow(feed);
