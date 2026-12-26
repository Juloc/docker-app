// <b-seasons> stands at the end of the track of a row of seasons (SeasonTabs). The row scrolls sideways by hand without it; for a mouse this script shows a round key at each end while more follows there, and lets the wheel over
// the row move it sideways until its end is reached (then the page scrolls on).
class BSeasons extends HTMLElement {
  #off = null;

  connectedCallback() {
    const row = this.parentElement?.querySelector('.season-tabs');
    if (!row) return;
    this.#off = new AbortController();
    const { signal } = this.#off;
    const keys = [...this.parentElement.querySelectorAll('.media-arrow')];
    const room = () => row.scrollWidth - row.clientWidth;
    const mark = () => { for (const key of keys) key.hidden = Number(key.dataset.step) < 0 ? row.scrollLeft < 3 : row.scrollLeft > room() - 3; };
    for (const key of keys) key.addEventListener('click', () => row.scrollBy({ left: Number(key.dataset.step) * row.clientWidth * 0.7, behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth' }), { signal });
    row.addEventListener('wheel', (event) => {
      if (event.ctrlKey || event.shiftKey || Math.abs(event.deltaX) > Math.abs(event.deltaY)) return;
      const step = event.deltaMode === 1 ? event.deltaY * 24 : event.deltaY;
      const to = Math.max(0, Math.min(room(), row.scrollLeft + step));
      if (Math.abs(to - row.scrollLeft) < 1) return;
      event.preventDefault();
      row.scrollLeft = to;
    }, { passive: false, signal });
    row.addEventListener('scroll', mark, { passive: true, signal });
    addEventListener('resize', mark, { signal });
    requestAnimationFrame(mark);        // after the row has brought the chosen one into view (Swipe.js)
  }

  disconnectedCallback() { this.#off?.abort(); }
}

customElements.define('b-seasons', BSeasons);
