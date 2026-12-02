// <b-region>: a piece of a page that is asked for again when the live stream names it (CODE-06). The server wrote the piece as it is at load, so without script the page is that state. With script the element listens to the page's
// stream (stream.js: one connection per address, shared with a feed) for the event "region" whose data is this region's name, asks the part at data-src through the one fragment function (the marker header, this origin only) and puts in
// only what changed: the children of the answer are compared one by one with those on the page, equal ones stay as they are (the focus, the selection and the scroll stay with them) and the others are replaced and glow. Nothing is
// emptied while the answer is on its way, so the room never changes; a failed ask changes nothing and is tried again at the next event. Events that come while an ask is on its way make ONE more ask after it.
import { fragment } from './dom.js';
import { subscribe } from './stream.js';

const LIMIT_MS = 20000;

class BRegion extends HTMLElement {
  #off = null;
  #run = null;
  #again = false;

  connectedCallback() {
    const name = this.dataset.region;
    if (!name) return;
    this.#off = subscribe(this.dataset.stream, 'region', (data) => { if (String(data).trim() === name) this.refresh(); });
  }

  disconnectedCallback() {
    if (this.#off) { this.#off(); this.#off = null; }
    if (this.#run) { this.#run.abort(); this.#run = null; }
  }

  /** Asks the part again now (an event does this; a page may too). */
  async refresh() {
    if (this.#run) { this.#again = true; return; }
    const control = new AbortController();
    this.#run = control;
    try {
      const address = new URL(this.dataset.src, location.href);
      if (address.origin !== location.origin) throw new Error('a part comes from this server only');
      const answer = await fetch(address, {
        credentials: 'same-origin',
        headers: { 'X-Base-Part': '1', Accept: 'text/html' },
        signal: AbortSignal.any([control.signal, AbortSignal.timeout(LIMIT_MS)]),
      });
      if (!answer.ok) throw new Error('status ' + answer.status);
      const markup = await answer.text();
      if (this.#run !== control) return;
      this.#put(fragment(markup));
    } catch (error) {
      /* the piece stays as it is; the next event asks again */
    } finally {
      if (this.#run === control) {
        this.#run = null;
        if (this.#again && this.isConnected) { this.#again = false; this.refresh(); }
      }
    }
  }

  #put(next) {
    const now = [...this.children];
    const incoming = [...next.children];
    const common = Math.min(now.length, incoming.length);
    for (let i = 0; i < common; i++) {
      if (now[i].isEqualNode(incoming[i])) continue;
      now[i].replaceWith(incoming[i]);
      this.#glow(incoming[i]);
    }
    for (let i = common; i < now.length; i++) now[i].remove();
    for (let i = common; i < incoming.length; i++) { this.append(incoming[i]); this.#glow(incoming[i]); }
  }

  #glow(el) {
    el.classList.add('flash');
    el.addEventListener('animationend', () => el.classList.remove('flash'), { once: true });
  }
}

customElements.define('b-region', BRegion);
