// A row that swipes sideways (tabs, a capsule, chips, columns: .swipe) shows a soft edge where there is more (the classes more-left and more-right of the stylesheet) and opens with the chosen item in the middle,
// so its neighbours show on both sides (Caddy 1, round 2b); a row of columns (.cols) opens at its start. A row that fits has neither class, so nothing fades. The stylesheet opens the row there from the first paint
// (scroll-initial-target, decision 1110), and where RowEnds stands beside it, it shows the keys and their edge; this script brings the chosen item into sight again when the width of the row changes, and at the load only
// in a browser that does not know that property. No script: the row still swipes.
// With RowEnds beside it (two round keys) a key goes on to the first item that was cut, and the wheel moves the row until its end is reached (then the page scrolls on), except over something that scrolls down for itself.
// <b-swipe> stands as the last child of the row and works on its parent.
const scrollsDown = (el, row) => {
  for (; el && el !== row; el = el.parentElement) if (el.scrollHeight > el.clientHeight + 1 && /auto|scroll/.test(getComputedStyle(el).overflowY)) return true;
  return false;
};

class BSwipe extends HTMLElement {
  #row = null;
  #watch = null;
  #off = null;
  #width = 0;
  #aim = null;      // where a key is taking the row: a second press goes on from there, not from the middle of the way
  #mark = () => {
    const row = this.#row;
    const max = row.scrollWidth - row.clientWidth - (parseFloat(getComputedStyle(row).paddingRight) || 0);     // the room at the end is not a cut item
    row.classList.toggle('more-left', row.scrollLeft > 2);
    row.classList.toggle('more-right', max > 2 && row.scrollLeft < max - 2);
  };

  // the chosen one in sight: in the middle; one so wide that it would reach the edge leaves a piece of the one before it to be seen beside the key (decision 1091)
  #seek() {
    const row = this.#row, current = row.classList.contains('cols') ? null : row.querySelector('[aria-current], [aria-selected="true"], .on');
    if (!current || row.scrollWidth <= row.clientWidth) return;
    const keys = row.parentElement?.matches('.swipe-box, .tab-panel');      // the keys follow the row, so while a page arrives they are not there yet
    row.scrollLeft = Math.min(current.offsetLeft - (row.clientWidth - current.offsetWidth) / 2, current.offsetLeft - (keys ? this.#edge() + 24 : 24));
  }

  // a turned phone, a switched device view: a row of another width shows its chosen item again (a finger's own scrolling is left alone)
  #sized = () => {
    const wide = this.#row.clientWidth;
    if (wide > 0 && wide !== this.#width) { this.#width = wide; this.#aim = null; this.#seek(); }
    this.#mark();
  };

  // how much of an end a key and its soft edge cover: what the stylesheet fades there (RowEnds.css)
  #edge() {
    return this.#row.classList.contains('cols') ? 46 : matchMedia('(min-width: 600px)').matches ? 88 : 52;
  }

  // the next page starts with the first item that was cut, the one before ends with the last: every item is once whole beside the keys
  #go(step) {
    const row = this.#row, wide = row.clientWidth, room = row.scrollWidth - wide, at = this.#aim ?? row.scrollLeft, edge = this.#edge();
    const items = [...row.children].flatMap((x) => getComputedStyle(x).display === 'contents' ? [...x.children] : x).filter((x) => x.offsetWidth);
    const cut = step > 0 ? items.find((x) => x.offsetLeft + x.offsetWidth > at + wide - edge) : items.findLast((x) => x.offsetLeft < at + edge);
    let to = !cut ? at : step > 0 ? cut.offsetLeft - edge : cut.offsetLeft + cut.offsetWidth - wide + edge;
    if ((to - at) * step < 40) to = at + step * wide * 0.7;
    to = Math.max(0, Math.min(room, to));
    this.#aim = Math.abs(to - row.scrollLeft) > 1 ? to : null;
    row.scrollTo({ left: to, behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth' });
  }

  #wheel = (e) => {
    const row = this.#row, room = row.scrollWidth - row.clientWidth;
    if (room < 3 || e.ctrlKey || e.shiftKey || Math.abs(e.deltaX) > Math.abs(e.deltaY) || scrollsDown(e.target, row)) return;
    this.#aim = null;
    const to = Math.max(0, Math.min(room, row.scrollLeft + (e.deltaMode === 1 ? e.deltaY * 24 : e.deltaY)));
    if (Math.abs(to - row.scrollLeft) < 1) return;
    e.preventDefault();
    row.scrollLeft = to;
  };

  connectedCallback() {
    const row = this.parentElement;
    if (!row) return;
    this.#row = row;
    this.#width = CSS.supports('scroll-initial-target', 'nearest') ? row.clientWidth : 0;       // the stylesheet has opened it at the chosen item
    this.#sized();
    row.addEventListener('scroll', this.#mark, { passive: true });
    this.#watch = new ResizeObserver(this.#sized);      // a turned phone, a font that arrives, a row that was hidden
    this.#watch.observe(row);
    for (const item of row.children) this.#watch.observe(item);
    // the keys come after the row, so while a page still arrives they may not be there yet: the press is heard on the box around both
    this.#off = new AbortController();
    const { signal } = this.#off;
    row.addEventListener('scrollend', () => { this.#aim = null; }, { signal });
    row.parentElement?.addEventListener('click', (e) => {
      const key = e.target instanceof Element ? e.target.closest('.swipe-end') : null;
      if (key && key.parentElement === row.parentElement) this.#go(Number(key.dataset.step));
    }, { signal });
    if (row.matches('.tabbar, .season-tabs, .cols')) row.addEventListener('wheel', this.#wheel, { passive: false, signal });
  }

  disconnectedCallback() {
    this.#row?.removeEventListener('scroll', this.#mark);
    this.#watch?.disconnect();
    this.#off?.abort();
  }
}

customElements.define('b-swipe', BSwipe);
