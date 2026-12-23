// <b-pager>: what the pager of the base does with script (CODE-06). Without it the pager is the real link "Load more" with a cursor in its address (LIST-01).
// The link's data-part is a Part of this server that answers the next rows as one wrapper (a ul) holding the items of the list, then the next pager. The items are added to the list that stands right before the pager (or the list whose id data-into names, for a list that is nested elsewhere),
// the pager is replaced by the next one (or goes when there is none), and the address of the page stays. They load when the end comes near and on a click. A failure leaves the real link, which still works.
import { fragment, styled } from './dom.js';

const LIMIT_MS = 20000;

class BPager extends HTMLElement {
  #watch = null;
  #busy = false;
  #onClick = (e) => {
    const link = e.target.closest('a[data-part]');
    if (!link || !this.contains(link) || e.ctrlKey || e.metaKey || e.shiftKey || e.button) return;   // a new tab or window: the real link
    e.preventDefault();
    this.#more(true);
  };

  connectedCallback() {
    this.addEventListener('click', this.#onClick);
    if (typeof IntersectionObserver === 'function') {
      this.#watch = new IntersectionObserver((entries) => { if (entries.some((e) => e.isIntersecting)) this.#more(false); }, { rootMargin: '0px 0px 600px 0px' });
      this.#watch.observe(this);
    }
  }

  disconnectedCallback() {
    this.removeEventListener('click', this.#onClick);
    if (this.#watch) { this.#watch.disconnect(); this.#watch = null; }
  }

  async #more(fallback) {
    const link = this.querySelector('a[data-part]');
    const list = this.dataset.into ? document.getElementById(this.dataset.into) : this.previousElementSibling;
    if (!link || !list || this.#busy || !this.isConnected) return;
    this.#busy = true;
    list.setAttribute('aria-busy', 'true');
    try {
      const address = new URL(link.dataset.part, location.href);
      if (address.origin !== location.origin) throw new Error('rows come from this server only');
      const answer = await fetch(address, { credentials: 'same-origin', headers: { 'X-Base-Part': '1', Accept: 'text/html' }, signal: AbortSignal.timeout(LIMIT_MS), redirect: 'error' });
      if (!answer.ok || new URL(answer.url).origin !== location.origin) throw new Error('status ' + answer.status);
      await styled(answer);
      const piece = fragment(await answer.text());
      if (!this.isConnected) return;
      const box = piece.firstElementChild;
      if (!box) throw new Error('no rows');
      const next = box.querySelector('b-pager');
      next?.remove();
      list.append(...box.childNodes);
      if (next) this.replaceWith(next); else this.remove();
    } catch {
      if (this.#watch) { this.#watch.disconnect(); this.#watch = null; }          // no more asking by itself; the real link is still there
      if (fallback && link.isConnected) location.assign(link.href);
    } finally {
      this.#busy = false;
      list.removeAttribute('aria-busy');
    }
  }
}

customElements.define('b-pager', BPager);
