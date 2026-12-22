// <b-range>: the two-handle range of the base (FormRange, CODE-06) over two real number inputs. The inputs stay the form's values under their own names and work alone; with script the groove above them
// gets the span filled in the accent colour and two knobs, kept in sync both ways. A knob is a focusable role="slider" named by the label of the range and the word of its field (both written by the server,
// I18N-01): arrow keys move by a step, Page keys by ten, Home and End to the least or greatest value. From never goes above to: a knob stops at the other; a typed number that crosses the other swaps the two
// (as the date range does). A move sends input and change events on the number field, so a page that listens to the field (a filter) hears the knob.
class BRange extends HTMLElement {
  #min = 0; #max = 100; #step = 1; #rail = null; #fill = null; #knobs = {}; #inputs = {};

  connectedCallback() {
    if (this.#rail) return;
    const rail = this.querySelector('.rr-rail');
    const from = this.querySelector('input[data-end="from"]'), to = this.querySelector('input[data-end="to"]');
    if (!rail || !from || !to) return;
    this.#rail = rail; this.#inputs = { from, to };
    this.#min = Number(this.dataset.min ?? 0); this.#max = Number(this.dataset.max ?? 100); this.#step = Number(this.dataset.step ?? 1) || 1;
    this.#fill = document.createElement('span'); this.#fill.className = 'rr-fill';
    rail.append(this.#fill);
    for (const end of ['from', 'to']) {
      const knob = document.createElement('span');
      knob.className = 'rr-knob'; knob.tabIndex = 0; knob.setAttribute('role', 'slider');
      knob.setAttribute('aria-labelledby', this.getAttribute('aria-labelledby') + ' ' + this.#inputs[end].id + '-word');
      knob.setAttribute('aria-valuemin', this.#min); knob.setAttribute('aria-valuemax', this.#max);
      knob.addEventListener('keydown', (e) => this.#key(e, end));
      knob.addEventListener('pointerdown', (e) => this.#down(e, end));
      knob.addEventListener('pointermove', (e) => this.#move(e, end));
      knob.addEventListener('pointerup', (e) => this.#up(e, end));
      knob.addEventListener('pointercancel', (e) => this.#up(e, end));
      rail.append(knob); this.#knobs[end] = knob;
      this.#inputs[end].addEventListener('input', () => this.#paint());
      this.#inputs[end].addEventListener('change', () => this.#typed());
    }
    rail.addEventListener('pointerdown', (e) => { if (e.target === rail || e.target === this.#fill) this.#jump(e); });
    this.#paint();
  }

  #value(end) { const text = this.#inputs[end].value.trim(), v = Number(text); return text === '' || Number.isNaN(v) ? null : v; }
  #snap(v) { return Math.min(this.#max, Math.max(this.#min, this.#min + Math.round((v - this.#min) / this.#step) * this.#step)); }
  #pct(v) { const span = this.#max - this.#min; return span > 0 ? Math.min(100, Math.max(0, ((v - this.#min) / span) * 100)) : 0; }

  #paint() {
    const f = this.#value('from') ?? this.#min, t = this.#value('to') ?? this.#max;
    const lo = Math.min(f, t), hi = Math.max(f, t);
    this.#rail.style.setProperty('--a', this.#pct(lo) + '%'); this.#rail.style.setProperty('--b', this.#pct(hi) + '%');
    for (const [end, v] of [['from', lo], ['to', hi]]) {
      this.#knobs[end].style.setProperty('--p', this.#pct(v) + '%'); this.#knobs[end].setAttribute('aria-valuenow', v);
    }
    this.#knobs.from.setAttribute('aria-valuemax', hi); this.#knobs.to.setAttribute('aria-valuemin', lo);
    this.#knobs.from.classList.toggle('top', lo >= this.#max); this.#knobs.to.classList.toggle('top', lo < this.#max);
  }

  // one end from a knob (it stops at the other end); the field's listeners hear it
  #set(end, v, final) {
    const other = this.#value(end === 'from' ? 'to' : 'from');
    let next = this.#snap(v);
    if (end === 'from' && other !== null) next = Math.min(next, other);
    if (end === 'to' && other !== null) next = Math.max(next, other);
    const input = this.#inputs[end];
    if (String(next) !== input.value) { input.value = String(next); input.dispatchEvent(new Event('input', { bubbles: true })); }
    if (final) input.dispatchEvent(new Event('change', { bubbles: true }));
    this.#paint();
  }

  #at(e) { const r = this.#rail.getBoundingClientRect(); return r.width > 0 ? this.#min + Math.min(1, Math.max(0, (e.clientX - r.left) / r.width)) * (this.#max - this.#min) : this.#min; }

  #key(e, end) {
    if (e.altKey || e.ctrlKey || e.metaKey) return;
    const v = this.#value(end) ?? (end === 'from' ? this.#min : this.#max), s = this.#step;
    const to = { ArrowRight: v + s, ArrowUp: v + s, ArrowLeft: v - s, ArrowDown: v - s, PageUp: v + 10 * s, PageDown: v - 10 * s, Home: this.#min, End: this.#max }[e.key];
    if (to === undefined) return;
    e.preventDefault(); this.#set(end, to, true);
  }

  #down(e, end) {
    if (e.button !== 0) return;
    e.preventDefault(); this.#knobs[end].focus(); this.#knobs[end].setPointerCapture(e.pointerId); this.#knobs[end].classList.add('drag');
  }
  #move(e, end) { if (this.#knobs[end].hasPointerCapture(e.pointerId)) this.#set(end, this.#at(e), false); }
  #up(e, end) {
    const k = this.#knobs[end];
    if (!k.hasPointerCapture(e.pointerId)) return;
    k.releasePointerCapture(e.pointerId); k.classList.remove('drag'); this.#set(end, this.#at(e), true);
  }

  // a press on the groove itself moves the nearer knob there
  #jump(e) {
    const v = this.#at(e), f = this.#value('from') ?? this.#min, t = this.#value('to') ?? this.#max;
    const end = f === t ? (v < f ? 'from' : 'to') : Math.abs(v - f) <= Math.abs(v - t) ? 'from' : 'to';
    this.#set(end, v, true); this.#knobs[end].focus();
  }

  // a number typed in a field, done: an empty or broken field goes back to its end of the range, both are kept inside it, and ends that crossed swap
  #typed() {
    let f = this.#snap(this.#value('from') ?? this.#min), t = this.#snap(this.#value('to') ?? this.#max);
    if (f > t) [f, t] = [t, f];
    this.#inputs.from.value = String(f); this.#inputs.to.value = String(t);
    this.#paint();
  }
}
customElements.define('b-range', BRange);
