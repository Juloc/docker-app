// <b-sortable>: the drag of a list the person puts in order (CODE-06). Without this script the up and down buttons of every row post the move; with it a grip stands in their place. A finger drags by the grip, a mouse by the whole row, the arrow keys on the grip
// move the row, Escape lets go without a move. The order travels as the hidden fields of the rows, in the order they stand, with the page's own form.
// After every move that changed the order the list says "sorted" (bubbling): detail.key now stands before the row with the key detail.before (null: at the end).

const SLIDE = { duration: 180, easing: 'ease-out' };
const still = () => matchMedia('(prefers-reduced-motion: reduce)').matches;

class BSortable extends HTMLElement {
  #drag = null;
  #events = null;

  connectedCallback() {
    this.#events = new AbortController();
    const on = { signal: this.#events.signal };
    this.addEventListener('click', (e) => this.#click(e), on);
    this.addEventListener('keydown', (e) => this.#key(e), on);
    this.addEventListener('pointerdown', (e) => this.#down(e), on);
    this.addEventListener('pointermove', (e) => this.#move(e), on);
    this.addEventListener('pointerup', (e) => { if (this.#drag && e.pointerId === this.#drag.id) { this.#drag.y = e.clientY; if (this.#drag.on) this.#paint(); this.#end(true); } }, on);
    this.addEventListener('pointercancel', () => this.#end(false), on);
    this.addEventListener('lostpointercapture', (e) => { if (e.target === this) this.#end(false); }, on);
    addEventListener('keydown', (e) => { if (e.key === 'Escape') this.#end(false); }, on);
  }

  disconnectedCallback() {
    this.#end(false);
    this.#events?.abort();
  }

  #rows() { return [...this.querySelectorAll('.sort-row')]; }

  #click(e) {
    const button = e.target.closest('button[name][value]');
    if (!button || button.disabled) return;
    const [, move] = /:(up|down)$/.exec(button.value) ?? [];
    if (!move) return;
    e.preventDefault();
    const row = button.closest('.sort-row');
    this.#step(row, move === 'up' ? -1 : 1);
    row.querySelector(`button[value$=":${move}"]:not(:disabled)`)?.focus();
  }

  #key(e) {
    const grip = e.target.closest?.('.sort-grip');
    if (!grip || (e.key !== 'ArrowUp' && e.key !== 'ArrowDown')) return;
    e.preventDefault();
    this.#step(grip.closest('.sort-row'), e.key === 'ArrowUp' ? -1 : 1);
    grip.focus();
  }

  // one place up or down; the rows slide from where they were to where they are (not for a person who asked for no motion)
  #step(row, by) {
    const other = by < 0 ? row.previousElementSibling : row.nextElementSibling;
    if (!other?.classList.contains('sort-row')) return;
    const before = new Map(this.#rows().map((r) => [r, r.getBoundingClientRect().top]));
    if (by < 0) other.before(row); else other.after(row);
    if (!still()) for (const r of this.#rows()) { const d = before.get(r) - r.getBoundingClientRect().top; if (d) r.animate([{ transform: `translateY(${d}px)` }, { transform: 'none' }], SLIDE); }
    this.#renew(row);
    this.#tell(row);
  }

  #tell(row) {
    const rows = this.#rows();
    this.dispatchEvent(new CustomEvent('sorted', { bubbles: true, detail: { key: row.dataset.key, before: rows[rows.indexOf(row) + 1]?.dataset.key ?? null } }));
  }

  #down(e) {
    const row = e.target.closest?.('.sort-row');
    const grip = e.target.closest?.('.sort-grip');
    if (!row || this.#drag || e.button || (!grip && (e.pointerType !== 'mouse' || e.target.closest('.switch, button, a, input')))) return;
    e.preventDefault();
    this.#drag = { row, id: e.pointerId, y: e.clientY, start: e.clientY + scrollY, on: false };
    this.setPointerCapture(e.pointerId);
    if (grip) this.#lift();
  }

  #move(e) {
    const d = this.#drag;
    if (!d || e.pointerId !== d.id) return;
    d.y = e.clientY;
    if (d.on) this.#paint(); else if (Math.abs(e.clientY + scrollY - d.start) > 4) this.#lift();
  }

  #lift() {
    const d = this.#drag, list = this.querySelector('.sortable'), rows = this.#rows();
    const tops = rows.map((r) => r.offsetTop), heights = rows.map((r) => r.offsetHeight);
    Object.assign(d, { on: true, list, rows, tops, heights, at: rows.indexOf(d.row), to: rows.indexOf(d.row), gap: rows.length > 1 ? tops[1] - tops[0] - heights[0] : 0 });
    d.slot = Object.assign(document.createElement('li'), { className: 'sort-slot' });
    d.slot.setAttribute('aria-hidden', 'true');
    d.slot.style.height = heights[d.at] + 'px';
    list.append(d.slot);
    d.row.classList.add('held');
    list.classList.add('busy');
    const scroll = () => {
      if (this.#drag !== d) return;
      if (d.y < 70) scrollBy(0, -8); else if (d.y > innerHeight - 70) scrollBy(0, 8);
      this.#paint();
      d.frame = requestAnimationFrame(scroll);
    };
    scroll();
  }

  #paint() {
    const d = this.#drag, { rows, tops, heights, at, row, gap } = d, h = heights[at];
    const end = tops[rows.length - 1] + heights[rows.length - 1] - h;
    const top = Math.max(tops[0] - 10, Math.min(end + 10, tops[at] + d.y + scrollY - d.start));
    const to = rows.filter((r, i) => i !== at && tops[i] + heights[i] / 2 < top + h / 2).length;
    d.to = to;
    row.style.transform = `translateY(${top - tops[at]}px) rotate(${this.classList.contains('f-b') ? 1.2 : -1.2}deg)`;
    rows.forEach((r, i) => { if (i !== at) r.style.transform = i > at && i <= to ? `translateY(${-h - gap}px)` : i < at && i >= to ? `translateY(${h + gap}px)` : ''; });
    d.slot.style.top = (to > at ? tops[to] + heights[to] - h : tops[to]) + 'px';
    if (this.dataset.drop) d.slot.textContent = this.dataset.drop.replace('{n}', String(to + 1));
  }

  #end(drop) {
    const d = this.#drag;
    if (!d) return;
    this.#drag = null;
    if (!d.on) return;
    cancelAnimationFrame(d.frame);
    const from = d.row.getBoundingClientRect().top;
    d.list.classList.remove('busy');
    d.slot.remove();
    for (const r of d.rows) r.style.transform = '';
    d.row.classList.remove('held');
    if (drop && d.to !== d.at) { const rest = d.rows.filter((r) => r !== d.row); d.list.insertBefore(d.row, rest[d.to] ?? null); this.#renew(d.row); this.#tell(d.row); }
    const delta = from - d.row.getBoundingClientRect().top;
    if (delta && !still()) d.row.animate([{ transform: `translateY(${delta}px)` }, { transform: 'none' }], SLIDE);
  }

  // the numbers, the ends and the words for a screen reader
  #renew(moved) {
    const rows = this.#rows();
    rows.forEach((r, i) => {
      const n = r.querySelector('.sort-n');
      if (n) n.textContent = String(i + 1);
      const up = r.querySelector('button[value$=":up"]'), down = r.querySelector('button[value$=":down"]');
      if (up) up.disabled = i === 0;
      if (down) down.disabled = i === rows.length - 1;
    });
    const status = this.querySelector('[role="status"]');
    if (status) status.textContent = (this.dataset.moved || '').replace('{n}', String(rows.indexOf(moved) + 1));
  }
}

customElements.define('b-sortable', BSortable);
