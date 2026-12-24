// <b-chart>: what a chart does with script (CODE-06). The picture is already drawn by the server; this adds the dashed cursor and the dark tip with every value of a place, that follow the pointer
// (a mouse), a tap and the arrow keys (Home, End, Escape). The keys of the legend, plain text without script, become buttons that hide or show the layer of their series: the scale is not drawn again, but the layers that stay are stacked again from 0 (ChartStack.js, decision 534) and the table keeps every value; the tip leaves out what is hidden. The values are read from the hidden table the server wrote (already formatted, in the language of the page), so no number is computed here.
import { h, styled, inert } from './dom.js';
import { stackPaths } from './ChartStack.js';

class BChart extends HTMLElement {
  #plot = null;
  #rows = [];
  #head = [];
  #cursor = null;
  #tip = null;
  #at = -1;
  #off = new Set();
  #kind = '';                                                                   // '' stacked areas, 'v' vertical bars, 'h' horizontal bars (a point is a slot, not a position on a line)
  #outside = (e) => { if (this.#plot && !this.#plot.contains(e.target)) this.#hide(); };

  connectedCallback() {
    this.#plot = this.querySelector('.ch-plot');
    this.#kind = this.classList.contains('ch-bars-h') ? 'h' : this.classList.contains('ch-bars') ? 'v' : '';
    const table = this.querySelector('table.ch-data');
    this.#legend();
    this.#select();
    if (!this.#plot || !table) return;
    this.#head = [...table.tHead.rows[0].cells].slice(1).map((c) => ({ label: c.textContent, s: c.dataset.s ?? null, total: c.hasAttribute('data-total'), goal: c.hasAttribute('data-goal') }));
    this.#rows = [...table.tBodies[0].rows].map((r) => ({ title: r.cells[0].dataset.title || r.cells[0].textContent, values: [...r.cells].slice(1).map((c) => c.textContent) }));
    if (!this.#rows.length) return;
    this.#cursor = h('div', { class: 'ch-cursor', hidden: true });
    this.#tip = h('div', { class: 'ch-tip', hidden: true, role: 'status' });
    this.#plot.append(this.#cursor, this.#tip);
    this.#plot.setAttribute('tabindex', '0');                                   // only a plot that can show its tip is a stop of the keyboard
    this.#plot.addEventListener('pointermove', (e) => this.#show(this.#indexAt(e)));
    this.#plot.addEventListener('pointerdown', (e) => this.#show(this.#indexAt(e)));
    this.#plot.addEventListener('pointerleave', (e) => { if (e.pointerType === 'mouse') this.#hide(); });
    this.#plot.addEventListener('keydown', (e) => this.#key(e));
    this.#plot.addEventListener('blur', () => this.#hide());
    document.addEventListener('pointerdown', this.#outside);                    // a tap elsewhere closes the box
  }

  disconnectedCallback() {
    document.removeEventListener('pointerdown', this.#outside);
    if (this.#cursor) { this.#cursor.remove(); this.#tip.remove(); this.#cursor = this.#tip = null; }
  }

  // a key of the legend becomes a button (same classes, same room); a pressed key shows its layer, an unpressed one hides it
  #legend() {
    for (const key of (this.closest('figure') ?? this).querySelectorAll('.ch-legend span.ch-key[data-k]')) {      // the legend stands before the element, in the same figure
      const button = h('button', { class: key.className, type: 'button', 'aria-pressed': 'true', 'data-k': key.dataset.k });
      button.append(...key.childNodes);
      button.addEventListener('click', () => this.#toggle(button));
      key.replaceWith(button);
    }
  }

  // the data selector (ChartSelect) is plain links; with script a click fetches the same page and puts the new chart in place of this one (the id of the chart is the key), the address follows
  #select() {
    const fig = this.closest('figure'), sel = fig?.querySelector('.ch-sel');
    if (!sel || sel.dataset.live) return;
    sel.dataset.live = '1';
    sel.addEventListener('click', async (e) => {
      const a = e.target.closest?.('a.ch-opt-k');
      if (!a || e.defaultPrevented || e.button || e.metaKey || e.ctrlKey || e.shiftKey) return;
      e.preventDefault();
      sel.classList.add('busy');
      try {
        const r = await fetch(a.href, { headers: { Accept: 'text/html' }, credentials: 'same-origin' });
        if (!r.ok || new URL(r.url).origin !== location.origin) throw new Error('no');
        await styled(r);
        const doc = new DOMParser().parseFromString(await r.text(), 'text/html');
        const key = fig.querySelector('.ch-plot, .ch-donut')?.getAttribute('aria-describedby') ?? fig.querySelector('p.sr-only')?.id;
        const next = key && doc.getElementById(key)?.closest('figure');
        if (!next) throw new Error('no');
        fig.replaceWith(inert(document.importNode(next, true)));
        history.replaceState(null, '', a.href);
      } catch { location.href = a.href; }
    });
  }

  #toggle(button) {
    const k = button.dataset.k, hide = button.getAttribute('aria-pressed') === 'true';
    if (hide) this.#off.add(k); else this.#off.delete(k);
    button.setAttribute('aria-pressed', String(!hide));
    for (const layer of this.querySelectorAll('.ch-layer[data-k]')) if (layer.dataset.k === k) layer.classList.toggle('ch-off', hide);
    if (this.#kind === '') this.#restack();
    if (this.#at >= 0) this.#show(this.#at);
  }

  // a stacked area: the layers that stay are drawn again from 0 under the scale of the server (data-top), from the values the server wrote (data-v)
  #restack() {
    const svg = this.querySelector('svg.ch-svg'), top = Number(svg?.dataset.top);
    const layers = [...this.querySelectorAll('.ch-face[data-v]')];
    if (!top || !layers.length) return;
    const paths = stackPaths(layers.map((l) => l.dataset.v.split(',').map(Number)), top, (s) => !this.#off.has(layers[s].parentNode.dataset.k), Number(svg.dataset.r));
    layers.forEach((l, s) => {
      if (!paths[s]) return;
      l.setAttribute('d', paths[s]);
      const rim = paths[s].slice(0, paths[s].indexOf('L'));
      for (const line of l.parentNode.querySelectorAll('.ch-rim, .ch-shade')) line.setAttribute('d', rim);
    });
  }

  #indexAt(e) {
    const r = this.#plot.getBoundingClientRect();
    if (this.#kind === 'h') {                                                   // rows have their own heights: the one whose bars are nearest
      const mids = this.#middles();
      return mids.reduce((best, m, i) => (Math.abs(m - (e.clientY - r.top)) < Math.abs(mids[best] - (e.clientY - r.top)) ? i : best), 0);
    }
    if (this.#kind === 'v') return Math.floor(((e.clientX - r.left) / r.width) * this.#rows.length);
    return Math.round(((e.clientX - r.left) / r.width) * (this.#rows.length - 1));
  }

  // the middle of the bars of every row, from the top of the plot
  #middles() {
    const top = this.#plot.getBoundingClientRect().top;
    // (a ranking's boxes are display: contents, so the bars and their tracks are what has a place)
    return [...this.querySelectorAll('.ch-row')].map((row) => {
      const boxes = [...row.querySelectorAll('.ch-track, .ch-bar')].map((e) => e.getBoundingClientRect()).filter((r) => r.height);
      return (Math.min(...boxes.map((r) => r.top)) + Math.max(...boxes.map((r) => r.bottom))) / 2 - top;
    });
  }

  #key(e) {
    const last = this.#rows.length - 1;
    if (e.key === 'Escape') { this.#hide(); return; }
    if (!['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown', 'Home', 'End'].includes(e.key)) return;
    e.preventDefault();
    this.#show(e.key === 'Home' ? 0 : e.key === 'End' ? last : (this.#at < 0 ? last : this.#at) + (e.key === 'ArrowRight' || e.key === 'ArrowDown' ? 1 : -1));
  }

  #show(i) {
    const last = this.#rows.length - 1;
    this.#at = Math.max(0, Math.min(last, i));
    const row = this.#rows[this.#at];
    const pct = this.#kind === 'h' ? (this.#middles()[this.#at] / this.#plot.getBoundingClientRect().height) * 100 : this.#kind ? ((this.#at + 0.5) / this.#rows.length) * 100 : last === 0 ? 50 : (this.#at / last) * 100;
    this.#cursor.hidden = false;
    if (this.#kind === 'h') this.#cursor.style.top = pct + '%'; else this.#cursor.style.left = pct + '%';
    const lines = [], goals = [];
    let total = null;
    for (let k = this.#head.length - 1; k >= 0; k--) {                          // the top layer first, as it stands on the picture; the total goes last
      const column = this.#head[k];
      if (column.goal) { goals.unshift(h('div', { class: 'ch-tip-row' }, h('span', { text: column.label }), h('span', { text: row.values[k] }))); continue; }      // a target line: no colour of a series
      if (!column.total && this.#off.has(String(k))) continue;                  // a hidden layer is not in the tip
      if (column.total) {
        if (!this.#off.size) total = h('div', { class: 'ch-tip-row total' }, h('span', { text: column.label }), h('span', { text: row.values[k] }));      // with a layer hidden the total of all would not match
        continue;
      }
      lines.push(h('div', { class: 'ch-tip-row' }, h('i', { class: 'ch-swatch ch-s' + column.s }), h('span', { text: column.label }), h('span', { text: row.values[k] })));
    }
    if (total) lines.push(total);
    this.#tip.replaceChildren(h('b', { text: row.title }), ...lines, ...goals);
    this.#tip.hidden = false;
    if (this.#kind === 'h') {                                                    // rows: the box stands at the right, above or below the row
      this.#tip.style.left = 'auto';
      this.#tip.style.right = '12px';
      this.#tip.style.top = pct > 55 ? 'auto' : `calc(${pct}% + 12px)`;
      this.#tip.style.bottom = pct > 55 ? `calc(${100 - pct}% + 12px)` : 'auto';
      return;
    }
    this.#tip.style.left = pct > 55 ? 'auto' : `calc(${pct}% + 14px)`;
    this.#tip.style.right = pct > 55 ? `calc(${100 - pct}% + 14px)` : 'auto';
  }

  #hide() {
    this.#at = -1;
    if (this.#cursor) { this.#cursor.hidden = true; this.#tip.hidden = true; }
  }
}

customElements.define('b-chart', BChart);
