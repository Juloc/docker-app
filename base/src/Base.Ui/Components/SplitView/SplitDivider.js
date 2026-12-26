// <b-splitdivider>: the line between the list and the entry of a SplitView (CODE-06). The element stands between the two panes, drawn with the page (without script the stylesheet leaves it out). Dragging writes the size as --split-side or --split-below on the
// root (the stylesheet holds it in its limits), and keeps it in this browser; SplitDivider.first.js sets it again before the first paint. Arrow keys 16 px, with Shift 64 px, Home and End to the limits, double click or Enter for the default.
const LEAST = { side: [320, 480], below: [200, 200] };     // [list, entry] in px, as in SplitView.css
const STEP = 16;
const BIG = 64;

class BSplitDivider extends HTMLElement {
  #way = 'side';
  #from = null;
  #watch = null;

  connectedCallback() {
    this.#way = this.dataset.arrange === 'below' ? 'below' : 'side';
    // on a page that came by a soft navigation the script before the first paint did not run
    this.#restore();
    this.addEventListener('pointerdown', this.#down);
    this.addEventListener('pointermove', this.#move);
    this.addEventListener('pointerup', this.#up);
    this.addEventListener('pointercancel', this.#up);
    this.addEventListener('lostpointercapture', this.#up);
    this.addEventListener('dblclick', this.#reset);
    this.addEventListener('keydown', this.#key);
    this.#watch = new ResizeObserver(() => this.#say());
    this.#watch.observe(this.parentElement);
    this.#watch.observe(this.previousElementSibling);
  }

  disconnectedCallback() {
    this.#watch?.disconnect();
    this.removeEventListener('pointerdown', this.#down);
    this.removeEventListener('pointermove', this.#move);
    this.removeEventListener('pointerup', this.#up);
    this.removeEventListener('pointercancel', this.#up);
    this.removeEventListener('lostpointercapture', this.#up);
    this.removeEventListener('dblclick', this.#reset);
    this.removeEventListener('keydown', this.#key);
    this.#from = null;
  }

  #restore() {
    let px = 0;
    try { px = Number.parseInt(localStorage.getItem('base.split.size.' + this.#way), 10); } catch { /* storage is off */ }
    if (px > 0) document.documentElement.style.setProperty('--split-' + this.#way, px + 'px');
  }

  #size(el) { const r = el.getBoundingClientRect(); return this.#way === 'side' ? r.width : r.height; }

  #now() { return Math.round(this.#size(this.previousElementSibling)); }

  #limits() {
    const [least, other] = LEAST[this.#way];
    return [least, Math.max(least, Math.round(this.#size(this.parentElement) - this.#size(this) - other))];
  }

  #set(px) {
    const [min, max] = this.#limits();
    const size = Math.round(Math.min(max, Math.max(min, px)));
    document.documentElement.style.setProperty('--split-' + this.#way, size + 'px');
    this.#say();
    return size;
  }

  #keep(size) {
    try { localStorage.setItem('base.split.size.' + this.#way, String(size)); } catch { /* a full or closed store: for this visit only */ }
  }

  #say() {
    if (!this.offsetParent) return;          // not displayed: the window is too small
    const [min, max] = this.#limits();
    this.setAttribute('aria-valuemin', String(min));
    this.setAttribute('aria-valuemax', String(max));
    this.setAttribute('aria-valuenow', String(this.#now()));
  }

  #reset = () => {
    document.documentElement.style.removeProperty('--split-' + this.#way);
    try { localStorage.removeItem('base.split.size.' + this.#way); } catch { /* storage is off */ }
    this.#say();
  };

  #down = (e) => {
    if (e.button !== 0) return;
    e.preventDefault();          // no text is selected while the line is dragged
    this.focus({ preventScroll: true });
    this.setPointerCapture(e.pointerId);
    this.#from = { at: this.#way === 'side' ? e.clientX : e.clientY, size: this.#now(), dragged: null };
    this.parentElement.classList.add('dragging');
  };

  #move = (e) => {
    if (!this.#from) return;
    const by = (this.#way === 'side' ? e.clientX : e.clientY) - this.#from.at;
    if (by === 0 && this.#from.dragged === null) return;          // a click alone keeps nothing
    this.#from.dragged = this.#set(this.#from.size + by);
  };

  #up = () => {
    if (!this.#from) return;
    if (this.#from.dragged !== null) this.#keep(this.#from.dragged);
    this.#from = null;
    this.parentElement.classList.remove('dragging');
  };

  #key = (e) => {
    if (e.altKey || e.ctrlKey || e.metaKey) return;
    const [back, on] = this.#way === 'side' ? ['ArrowLeft', 'ArrowRight'] : ['ArrowUp', 'ArrowDown'];
    const step = e.shiftKey ? BIG : STEP;
    const [min, max] = this.#limits();
    const to = e.key === back ? this.#now() - step : e.key === on ? this.#now() + step : e.key === 'Home' ? min : e.key === 'End' ? max : null;
    if (to !== null) this.#keep(this.#set(to));
    else if (e.key === 'Enter') this.#reset();
    else return;
    e.preventDefault();
  };
}

customElements.define('b-splitdivider', BSplitDivider);
