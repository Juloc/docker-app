// <b-foldlater data-from="…">: the body of a folding card that comes when the card is opened (FoldCard.Later). It holds a link to the page with this card open, which is the way without script and after a fault.
// The body is asked for once, as soon as the pointer or the focus reaches the head, so it is there with the press.
import { askPart } from './Swap.js';

customElements.define('b-foldlater', class extends HTMLElement {
  #stop = null;
  #asked = null;

  connectedCallback() {
    const card = this.closest('details'), head = card?.querySelector(':scope > summary');
    if (!head) return;
    this.#stop = new AbortController();
    const { signal } = this.#stop;
    for (const type of ['pointerenter', 'focus']) head.addEventListener(type, () => { this.#ask(); }, { signal });
    card.addEventListener('toggle', () => { if (card.open) this.#show(); }, { signal });
    if (card.open) this.#show();
  }

  disconnectedCallback() { this.#stop?.abort(); }

  #ask() { return this.#asked ??= askPart(this.dataset.from).catch(() => null); }

  async #show() {
    this.setAttribute('aria-busy', 'true');
    const body = await this.#ask();
    if (!this.isConnected) return;
    if (body) { this.replaceWith(document.importNode(body, true)); return; }
    this.#asked = null;                     // the link stays; the next press asks again
    this.removeAttribute('aria-busy');
  }
});
