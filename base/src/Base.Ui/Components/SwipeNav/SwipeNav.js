// SwipeNav (decision 910): a swipe on the area presses the page's own previous or next link. Passive listeners only: it never holds back a scroll. No motion of its own.
const EDGE = 24, FAR = 60;

// -1 previous, 1 next, 0 nothing: a finger that went far enough sideways and clearly more sideways than up or down, fast enough to be no drag of a selection
export const swipeStep = (dx, dy, ms) => (ms <= 700 && Math.abs(dx) >= FAR && Math.abs(dx) > 2 * Math.abs(dy) ? (dx > 0 ? -1 : 1) : 0);

// whether a touch that starts here may be a swipe: not at the screen's edge, not on a field or a thing that is dragged, not inside something that scrolls sideways
export function mayStart(x, target, area, width, style = (el) => getComputedStyle(el)) {
  if (x < EDGE || x > width - EDGE) return false;
  for (let el = target; el && el !== area; el = el.parentElement) {
    if (el.matches?.('input, textarea, select, [contenteditable]:not([contenteditable="false"]), [draggable="true"], [data-swipes], dialog, [popover]')) return false;
    if (el.scrollWidth > el.clientWidth + 1 && /auto|scroll/.test(style(el).overflowX)) return false;
  }
  return true;
}

// the links are the element's own: in a phone's top bar they stand outside the area
function listen(area, links, signal) {
  let start = null;
  const drop = () => { start = null; };
  const on = { passive: true, signal };
  area.addEventListener('touchstart', (e) => {
    const t = e.touches[0];
    start = e.touches.length === 1 && !(window.visualViewport?.scale > 1.05) && mayStart(t.clientX, e.target, area, innerWidth) ? { x: t.clientX, y: t.clientY, at: e.timeStamp } : null;
  }, on);
  area.addEventListener('touchmove', (e) => {
    if (!start) return;
    const t = e.touches[0], dx = Math.abs(t.clientX - start.x), dy = Math.abs(t.clientY - start.y);
    if (e.touches.length > 1 || (dy > 10 && dy > dx)) drop();           // it scrolls, or it pinches
  }, on);
  area.addEventListener('touchend', (e) => {
    const from = start;
    drop();
    if (!from || e.touches.length || getSelection()?.isCollapsed === false) return;
    const t = e.changedTouches[0];
    const step = swipeStep(t.clientX - from.x, t.clientY - from.y, e.timeStamp - from.at);
    if (step) links.querySelector(`[data-swipe="${step < 0 ? 'prev' : 'next'}"]`)?.click();
  }, on);
  area.addEventListener('touchcancel', drop, on);
}

// <b-swipenav> holds the two links; the listeners stand on the area around it (or the page's main) as long as it does
if (typeof customElements !== 'undefined') {
  customElements.define('b-swipenav', class extends HTMLElement {
    #stop = null;

    connectedCallback() {
      const area = this.closest('[data-swipe-area]') ?? document.querySelector('main');
      if (!area) return;
      this.#stop = new AbortController();
      listen(area, this, this.#stop.signal);
    }

    disconnectedCallback() { this.#stop?.abort(); }
  });
}
