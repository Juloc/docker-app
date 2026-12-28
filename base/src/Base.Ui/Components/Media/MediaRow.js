// <b-rowscroll> stands as the last child of a media row and works on its parent. The row scrolls sideways by hand without it (the cards are one scroller); this script makes the two round arrows of the head scroll the row
// by about a page: smooth unless the person prefers less motion. An arrow is off while there is nothing more on its side. A row that is not drawn yet (it stands under the window, content-visibility) or that arrives later
// (Deferred) has no width of its cards at that moment, so the row and its list are watched and measured again when they get one; measured once, both arrows stayed off for good.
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
      if (document.querySelector('b-viewsize[data-held]')) return;       // the size of the cards is being dragged: measured once, when it is let go
      const max = row.scrollWidth - row.clientWidth;
      const at = Math.abs(row.scrollLeft);
      for (const b of buttons) b.disabled = Number(b.dataset.step) < 0 ? at < 2 : at > max - 2;
    };
    for (const b of buttons) {
      on(b, 'click', () => row.scrollBy({ left: Number(b.dataset.step) * rtl() * row.clientWidth * 0.9, behavior: calm.matches ? 'auto' : 'smooth' }));
    }
    on(row, 'scroll', mark, { passive: true });
    on(window, 'b-sized', mark);
    on(row, 'contentvisibilityautostatechange', () => requestAnimationFrame(mark));
    const watch = new ResizeObserver(mark);
    watch.observe(row);
    for (const list of row.children) watch.observe(list);
    this.#off.push(() => watch.disconnect());
    mark();
  }

  disconnectedCallback() { this.#off.forEach((off) => off()); this.#off = []; }
}

customElements.define('b-rowscroll', BRowScroll);
