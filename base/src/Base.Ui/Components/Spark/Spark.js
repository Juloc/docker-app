// <b-spark>: a spark that names its times (decision 973). The server wrote the line, the times under it and a hidden table of every time and value, already as words; this only shows a line, a point and the chart's dark tip
// at the value nearest the mouse or finger, or at the one the arrow keys walk to (Home, End, Escape). A finger still scrolls the page up and down (touch-action: pan-y in Spark.css); a click is never taken, so a spark
// inside a link follows the link. It writes text only (SEC-05); the place of the tip is set through the CSSOM.
import { h } from './dom.js';

class BSpark extends HTMLElement {
  #rows = [];
  #at = -1;
  #parts = null;
  #outside = (e) => { if (!this.contains(e.target)) this.#hide(); };

  connectedCallback() {
    this.#rows = [...this.querySelectorAll('table.spark-data tr')].map((r) => ({ title: r.cells[0].textContent, value: r.cells[1].textContent }));
    this.#parts = { line: h('span', { class: 'ch-cursor spark-mark', hidden: true }), point: h('span', { class: 'spark-point', hidden: true }), tip: h('div', { class: 'ch-tip', hidden: true, role: 'status' }) };
    this.append(this.#parts.line, this.#parts.point, this.#parts.tip);
    this.setAttribute('tabindex', '0');
    this.addEventListener('pointermove', this.#pointer);
    this.addEventListener('pointerdown', this.#pointer);
    this.addEventListener('pointerleave', (e) => { if (e.pointerType === 'mouse') this.#hide(); });
    this.addEventListener('pointercancel', () => this.#hide());                 // the finger went on to scroll the page
    this.addEventListener('keydown', (e) => this.#key(e));
    this.addEventListener('blur', () => this.#hide());
    document.addEventListener('pointerdown', this.#outside);
  }

  disconnectedCallback() {
    document.removeEventListener('pointerdown', this.#outside);
    if (this.#parts) for (const part of Object.values(this.#parts)) part.remove();
    this.#parts = null;
  }

  #pointer = (e) => {
    const r = this.querySelector('.spark').getBoundingClientRect(), share = (e.clientX - r.left) / r.width, n = this.#rows.length;
    // columns are slots, a line has its points at both ends
    this.#show(this.querySelector('span.spark') ? Math.floor(share * n) : Math.round(share * (n - 1)));
  };

  #key(e) {
    const last = this.#rows.length - 1;
    if (e.key === 'Escape') { this.#hide(); return; }
    if (!['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown', 'Home', 'End'].includes(e.key)) return;
    e.preventDefault();
    this.#show(e.key === 'Home' ? 0 : e.key === 'End' ? last : (this.#at < 0 ? last : this.#at) + (e.key === 'ArrowRight' || e.key === 'ArrowDown' ? 1 : -1));
  }

  // where value i stands, in px from the top left of this element
  #place(i) {
    const own = this.getBoundingClientRect(), spark = this.querySelector('.spark'), r = spark.getBoundingClientRect();
    const column = spark.querySelectorAll('i')[i];
    if (column) { const c = column.getBoundingClientRect(); return { x: c.left + c.width / 2 - own.left, y: c.top - own.top }; }
    const points = spark.querySelector('.sp-line').getAttribute('d').split(/[ML ]+/).filter(Boolean).map(Number);
    const k = this.#rows.length === 1 ? 0 : i;
    return { x: r.left - own.left + points[2 * k] / 100 * r.width, y: r.top - own.top + points[2 * k + 1] / 32 * r.height };
  }

  #show(i) {
    if (!this.#rows.length) return;
    this.#at = Math.max(0, Math.min(this.#rows.length - 1, i));
    const { line, point, tip } = this.#parts, row = this.#rows[this.#at];
    const { x, y } = this.#place(this.#at);
    tip.replaceChildren(h('b', { text: row.title }), h('div', { class: 'ch-tip-row' }, h('span', { text: row.value })));
    line.hidden = point.hidden = tip.hidden = false;
    line.style.left = point.style.left = x + 'px';
    point.style.top = y + 'px';
    this.#fit(x);
  }

  // the tip stays inside the card (where the spark stands in one) and the window: above the line where there is room, else below it, else beside the point over the line (a flat card with no room either way)
  #fit(x) {
    const { tip } = this.#parts, own = this.getBoundingClientRect(), holder = this.closest('.panel, .card, .trio.raised > *'),
      card = holder ? holder.getBoundingClientRect() : { left: 0, top: 0, right: document.documentElement.clientWidth, bottom: document.documentElement.clientHeight };
    const low = Math.max(card.left, 0) + 4, high = Math.min(card.right, document.documentElement.clientWidth) - 4;
    const roof = Math.max(card.top, 0), floor = Math.min(card.bottom, document.documentElement.clientHeight);
    const width = tip.offsetWidth, height = tip.offsetHeight;
    let left = own.left + x - width / 2, top = own.top - height - 8;
    if (top < roof) top = own.bottom + 8;
    if (top + height > floor) {
      top = Math.max(roof, Math.min(floor - height, own.top + (own.height - height) / 2));
      left = own.left + x + 14 + width <= high ? own.left + x + 14 : own.left + x - 14 - width;
    }
    tip.style.left = Math.max(low, Math.min(high - width, left)) - own.left + 'px';
    tip.style.top = top - own.top + 'px';
  }

  #hide() {
    this.#at = -1;
    if (this.#parts) for (const part of Object.values(this.#parts)) part.hidden = true;
  }
}

customElements.define('b-spark', BSpark);
