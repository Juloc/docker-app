// A row that swipes sideways (tabs, a capsule, chips: .swipe) shows a soft edge where there is more (the classes more-left and more-right of the stylesheet) and opens with the chosen item in the middle,
// so its neighbours show on both sides (Caddy 1, round 2b). A row that fits has neither class, so nothing fades. No script: the row still swipes, without the edge.
// <b-swipe> stands as the last child of the row and works on its parent.
class BSwipe extends HTMLElement {
  #row = null;
  #watch = null;
  #mark = () => {
    const row = this.#row;
    const max = row.scrollWidth - row.clientWidth - (parseFloat(getComputedStyle(row).paddingRight) || 0);     // the room at the end is not a cut item
    row.classList.toggle('more-left', row.scrollLeft > 2);
    row.classList.toggle('more-right', max > 2 && row.scrollLeft < max - 2);
  };

  connectedCallback() {
    const row = this.parentElement;
    if (!row) return;
    this.#row = row;
    const current = row.querySelector('[aria-current], [aria-selected="true"], .on');
    if (current && row.scrollWidth > row.clientWidth) row.scrollLeft = current.offsetLeft - (row.clientWidth - current.offsetWidth) / 2;
    this.#mark();
    row.addEventListener('scroll', this.#mark, { passive: true });
    this.#watch = new ResizeObserver(this.#mark);      // a turned phone, a font that arrives, a row that was hidden
    this.#watch.observe(row);
    for (const item of row.children) this.#watch.observe(item);
  }

  disconnectedCallback() {
    this.#row?.removeEventListener('scroll', this.#mark);
    this.#watch?.disconnect();
  }
}

customElements.define('b-swipe', BSwipe);
