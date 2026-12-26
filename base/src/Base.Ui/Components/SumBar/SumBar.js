// <b-sumbar data-follow>: asks the part again every two seconds while something runs and puts the new figures in place (the keys keep the focus). When the part says data-done, the named parts of that page are put in place of
// these (data-swap, Swap.js) and the address is taken over; only a page that names no part is loaded. Without script the page says what stood when it was written.
import { askPart, askPage, swapIn } from './Swap.js';

class BSumBar extends HTMLElement {
  #timer = null;

  connectedCallback() { if (this.dataset.follow) this.#wait(); }
  disconnectedCallback() { clearTimeout(this.#timer); }

  #wait() { this.#timer = setTimeout(() => this.#ask(), 2000); }

  async #ask() {
    try {
      const next = (await askPart(this.dataset.follow))?.querySelector('.sum-bar');
      if (next) {
        if (next.dataset.done) { await this.#end(next.dataset.done); return; }
        for (const part of ['.sum-figure', '.sum-track']) {
          const now = this.querySelector(part), then = next.querySelector(part);
          if (now && then && !now.isEqualNode(then)) now.replaceWith(document.importNode(then, true));
        }
      }
    } catch { /* the next turn asks again */ }
    if (this.isConnected) this.#wait();
  }

  async #end(done) {
    if (new URL(done, location.href).origin !== location.origin) return;
    const page = await askPage(done);
    const names = [...document.querySelectorAll('[data-swap]')].map((part) => part.dataset.swap);
    const bar = page?.querySelector('b-sumbar');
    if (!names.length || !page || !swapIn(page, names, document.body, null, false, true)) { location.replace(done); return; }
    if (this.isConnected) { if (bar) this.replaceWith(document.importNode(bar, true)); else this.remove(); }
    history.replaceState(history.state, '', done);
  }
}

customElements.define('b-sumbar', BSumBar);
