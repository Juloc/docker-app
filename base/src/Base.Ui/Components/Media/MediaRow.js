// <b-rowscroll> stands as the last child of a media row and works on its parent. The row scrolls sideways by hand without it (the cards are one scroller); this script only shows the two round arrows of the head
// (hidden in the markup) and makes them scroll the row by about a page: smooth unless the person prefers less motion. An arrow is off while there is nothing more on its side.
class BRowScroll extends HTMLElement {
  #off = [];

  connectedCallback() {
    const root = this.parentElement;
    const row = root?.querySelector('.media-scroll');
    const buttons = root ? [...root.querySelectorAll('.media-arrow')] : [];
    if (!row || !buttons.length) return;
    const calm = matchMedia('(prefers-reduced-motion: reduce)');
    const on = (target, name, fn, opts) => { target.addEventListener(name, fn, opts); this.#off.push(() => target.removeEventListener(name, fn, opts)); };
    const rtl = () => getComputedStyle(row).direction === 'rtl' ? -1 : 1;
    const mark = () => {
      const max = row.scrollWidth - row.clientWidth;
      const at = Math.abs(row.scrollLeft);
      for (const b of buttons) b.disabled = Number(b.dataset.step) < 0 ? at < 2 : at > max - 2;
    };
    for (const b of buttons) {
      b.hidden = false;
      on(b, 'click', () => row.scrollBy({ left: Number(b.dataset.step) * rtl() * row.clientWidth * 0.9, behavior: calm.matches ? 'auto' : 'smooth' }));
    }
    on(row, 'scroll', mark, { passive: true });
    on(window, 'resize', mark);
    mark();
  }

  disconnectedCallback() { this.#off.forEach((off) => off()); this.#off = []; }
}

customElements.define('b-rowscroll', BRowScroll);
