// <b-clockpick>: the time field of the base over a real <input type="time"> (CODE-06), which keeps its name and value (HH:mm) and works alone without script. The face is Android's: the hour and the minute as two plates above a
// round dial; a tap or a drag sets the hand, after the hour the dial goes on to the minutes, every minute can be reached by dragging. A tap on the plate that is already active lets the person type the digits.
// Arrow keys change the plate that has the focus (both are spinbuttons). Two ways: with data-open the face stands in its card and writes the input at once (the card's own keys send the form); else the server writes a
// key that says the time, and it opens the face as a sheet on a phone and a window on a computer, with "no time" and "done". Positions are SVG attributes, never inline style (CSP).
import { h, nextId, onlyCloses } from './dom.js';
import { opened } from './Step.js';
import { SIZE, MIDDLE, PLATE, format, parse, startOf, hourAt, minuteAt, hourPlace, minutePlace, step, typed } from './ClockPlan.js';

const WORDS = ['hour', 'minute', 'face', 'none', 'done', 'empty'];
const NS = 'http://www.w3.org/2000/svg';
const svg = (name, attrs = {}) => { const el = document.createElementNS(NS, name); for (const [k, v] of Object.entries(attrs)) el.setAttribute(k, v); return el; };

class BClockPick extends HTMLElement {
  #input = null;
  #key = null;
  #words = {};
  #ui = null;
  #time = { hour: 12, minute: 0 };
  #mode = 'hour';
  #buffer = '';
  #pop = null;

  connectedCallback() {
    if (this.#input) return;
    this.#input = this.querySelector(':scope > input');
    if (!this.#input) return;
    (this.dataset.words || '').split('|').forEach((text, i) => { this.#words[WORDS[i]] = text; });
    const open = this.hasAttribute('data-open');
    this.#key = this.querySelector(':scope > .ck-button');
    if (!open && !this.#key) return;
    const changed = this.#input.value !== this.#input.defaultValue;
    this.#input.type = 'hidden';
    if (open) {
      const clock = this.querySelector(':scope > .ck-clock');       // the server wrote the face (ClockPick.cs)
      if (!clock) return;
      this.#wire(clock);
      this.#time = parse(this.#input.value) ?? { hour: +this.#ui.hour.value, minute: +this.#ui.minute.value };
      this.#input.value = format(this.#time.hour, this.#time.minute);       // "done" sends what is seen
      this.#paint();
      return;
    }
    this.#key.id = this.#input.id || nextId('ck');
    this.#input.removeAttribute('id');
    this.#key.disabled = this.#input.disabled;
    this.#key.setAttribute('aria-haspopup', 'dialog');
    this.#key.setAttribute('aria-expanded', 'false');
    this.#key.addEventListener('click', () => this.#show());
    this.#input.addEventListener('change', () => this.#label());
    this.#input.form?.addEventListener('reset', () => setTimeout(() => this.#label()));
    if (changed) this.#label();
  }

  disconnectedCallback() { this.#close(false); }

  // the key says the time, or what the field is
  #label() {
    const value = this.#key.querySelector('.bd-value'), t = parse(this.#input.value);
    value.textContent = t ? format(t.hour, t.minute) : this.#words.empty;
    value.classList.toggle('none', !t);
  }

  #store(text) {
    if (this.#input.value === text) return;
    this.#input.value = text;
    this.#input.dispatchEvent(new Event('input', { bubbles: true }));
    this.#input.dispatchEvent(new Event('change', { bubbles: true }));
  }

  // ---- the face ----

  // the face of the sheet (a field opens it): the same as the server writes for the open one
  #build() {
    const plate = (field) => h('input', { class: 'ck-plate', type: 'text', inputmode: 'numeric', readonly: true, role: 'spinbutton', autocomplete: 'off', 'aria-label': this.#words[field], 'aria-valuemin': '0', 'aria-valuemax': field === 'hour' ? '23' : '59', enterkeyhint: 'done' });
    const face = svg('svg', { class: 'ck-face', viewBox: `0 0 ${SIZE} ${SIZE}`, role: 'img', 'aria-label': this.#words.face, focusable: 'false' });
    face.append(svg('circle', { class: 'ck-pin', cx: MIDDLE, cy: MIDDLE, r: 4 }), svg('line', { class: 'ck-hand', x1: MIDDLE, y1: MIDDLE }), svg('circle', { class: 'ck-knob', r: PLATE }), svg('g'),
      svg('text', { class: 'ck-chosen', 'text-anchor': 'middle', 'dominant-baseline': 'central' }));
    const clock = h('div', { class: 'ck-clock' }, h('div', { class: 'ck-head' }, plate('hour'), h('span', { class: 'ck-colon', 'aria-hidden': 'true', text: ':' }), plate('minute')), h('div', { class: 'ck-dial' }, face));
    this.#wire(clock);
    return clock;
  }

  #wire(clock) {
    const [hour, minute] = clock.querySelectorAll('.ck-plate');
    for (const [field, el] of [['hour', hour], ['minute', minute]]) {
      el.addEventListener('click', () => this.#tap(field, el));
      el.addEventListener('focus', () => { if (this.#mode !== field) { this.#mode = field; this.#buffer = ''; this.#paint(); } });
      el.addEventListener('keydown', (e) => this.#onKey(field, e));
      el.addEventListener('beforeinput', (e) => this.#type(field, e));
      el.addEventListener('blur', () => { if (!el.readOnly) { el.readOnly = true; this.#buffer = ''; this.#paint(); } });
    }
    const [face, hand, knob, numbers, chosen] = ['.ck-face', '.ck-hand', '.ck-knob', 'g', '.ck-chosen'].map((part) => clock.querySelector(part));
    this.#drag(face);
    this.#ui = { hour, minute, hand, knob, numbers, chosen, face };
  }

  #paint() {
    const ui = this.#ui;
    if (!ui) return;
    const { hour, minute } = this.#time, hours = this.#mode === 'hour';
    for (const field of ['hour', 'minute']) {
      const el = ui[field], value = this.#time[field];
      el.value = String(value).padStart(2, '0');
      el.setAttribute('aria-valuenow', String(value));
      el.setAttribute('aria-valuetext', el.value);
      el.classList.toggle('on', field === this.#mode);
      el.classList.toggle('typing', !el.readOnly);
    }
    const list = hours ? Array.from({ length: 24 }, (_, i) => i) : Array.from({ length: 12 }, (_, i) => i * 5);
    if (ui.numbers.dataset.of !== this.#mode) {
      ui.numbers.dataset.of = this.#mode;
      ui.numbers.replaceChildren(...list.map((n) => {
        const { x, y } = hours ? hourPlace(n) : minutePlace(n);
        const text = svg('text', { class: 'ck-num' + (hours && (n === 0 || n > 12) ? ' inner' : ''), x, y, 'text-anchor': 'middle', 'dominant-baseline': 'central', 'data-n': n });
        text.textContent = hours && n !== 0 ? String(n) : String(n).padStart(2, '0');
        return text;
      }));
    }
    const value = hours ? hour : minute, { x, y } = hours ? hourPlace(hour) : minutePlace(minute);
    for (const el of [ui.hand, ui.knob, ui.chosen]) {
      if (el === ui.hand) { el.setAttribute('x2', x); el.setAttribute('y2', y); }
      else if (el === ui.knob) { el.setAttribute('cx', x); el.setAttribute('cy', y); }
      else { el.setAttribute('x', x); el.setAttribute('y', y); el.textContent = hours && value !== 0 ? String(value) : String(value).padStart(2, '0'); }
    }
    // as on Android: a number the plate lies on, wholly or in part, is not drawn
    for (const t of ui.numbers.children) t.classList.toggle('under', Math.hypot(t.getAttribute('x') - x, t.getAttribute('y') - y) < PLATE + 11);
  }

  #set(field, value) {
    this.#time = { ...this.#time, [field]: value };
    this.#paint();
    if (this.hasAttribute('data-open')) this.#store(format(this.#time.hour, this.#time.minute));
  }

  #switch(field) { this.#mode = field; this.#buffer = ''; this.#paint(); }

  #drag(face) {
    let down = false;
    const read = (e) => {
      const r = face.getBoundingClientRect(), k = SIZE / r.width;
      const dx = (e.clientX - r.left) * k - MIDDLE, dy = (e.clientY - r.top) * k - MIDDLE;
      this.#set(this.#mode, this.#mode === 'hour' ? hourAt(dx, dy) : minuteAt(dx, dy));
    };
    face.addEventListener('pointerdown', (e) => {
      if (e.button) return;
      e.preventDefault();
      down = true;
      face.setPointerCapture(e.pointerId);
      document.activeElement?.blur?.();         // the keyboard of typed digits goes away
      read(e);
    });
    face.addEventListener('pointermove', (e) => { if (down) read(e); });
    face.addEventListener('pointerup', () => { if (!down) return; down = false; if (this.#mode === 'hour') this.#switch('minute'); });
    face.addEventListener('pointercancel', () => { down = false; });
  }

  // a tap on the plate that is already active opens the keyboard for digits; on the other one it only switches
  #tap(field, el) {
    if (this.#mode !== field) { this.#switch(field); return; }
    if (el.readOnly) {
      el.readOnly = false;
      this.#buffer = '';
      el.blur(); el.readOnly = false; el.focus();       // a focus of a field that takes text, inside the press: the keyboard comes
      this.#paint();
    }
    el.select();
  }

  #digit(field, digit) {
    const read = typed(this.#buffer, digit, field === 'hour' ? 23 : 59);
    this.#buffer = read.done ? '' : read.text;
    this.#set(field, read.value);
    if (read.done && field === 'hour') {
      const next = this.#ui.minute, typing = !this.#ui.hour.readOnly;
      this.#switch('minute');
      if (typing) { next.readOnly = false; this.#ui.hour.readOnly = true; }
      next.focus(); this.#paint();
      if (typing) next.select();
    }
  }

  #type(field, e) {
    e.preventDefault();
    for (const c of e.data ?? '') if (/\d/.test(c)) this.#digit(this.#mode, c);
  }

  #onKey(field, e) {
    const size = field === 'hour' ? 24 : 60, by = { ArrowUp: 1, ArrowRight: 1, ArrowDown: -1, ArrowLeft: -1, PageUp: field === 'hour' ? 6 : 5, PageDown: field === 'hour' ? -6 : -5 }[e.key];
    if (by !== undefined) { e.preventDefault(); this.#buffer = ''; this.#set(field, step(this.#time[field], by, size)); }
    else if (e.key === 'Home' || e.key === 'End') { e.preventDefault(); this.#set(field, e.key === 'Home' ? 0 : size - 1); }
    else if (/^\d$/.test(e.key) && !e.ctrlKey && !e.metaKey && !e.altKey) { e.preventDefault(); this.#digit(field, e.key); }
    else if (e.key === 'Enter') {
      e.preventDefault();
      if (this.#pop) this.#take();
      else this.#input.form?.requestSubmit();
    }
  }

  // ---- the sheet ----

  #show() {
    if (this.#pop || this.#key.disabled) return;
    this.#time = parse(this.#input.value) ?? startOf(new Date());
    this.#mode = 'hour'; this.#buffer = '';
    const label = document.querySelector(`label[for="${CSS.escape(this.#key.id)}"]`)?.textContent || this.#words.empty;
    const none = h('button', { class: 'btn', type: 'button', text: this.#words.none });
    const done = h('button', { class: 'btn go', type: 'button', text: this.#words.done });
    const pop = h('div', { class: 'dd-list bd-pop ck-pop', role: 'dialog', 'aria-label': label },
      h('div', { class: 'dd-title', text: label }), this.#build(), h('div', { class: 'ck-foot' }, none, done));
    const scrim = h('div', { class: 'dd-scrim' });
    none.addEventListener('click', () => { this.#store(''); this.#label(); this.#close(true); });
    done.addEventListener('click', () => this.#take());
    scrim.addEventListener('click', () => this.#close(false));
    pop.addEventListener('keydown', (e) => {
      if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); this.#close(true); }
    });
    const outside = (e) => { if (e.target !== scrim && !pop.contains(e.target) && !this.contains(e.target)) { this.#close(false); onlyCloses(e, this.closest('.fb-form, .fb-stack')); } };
    document.addEventListener('pointerdown', outside, true);
    const host = this.closest('dialog') || document.body;
    for (const el of [scrim, pop]) { el.setAttribute('popover', 'manual'); host.append(el); el.showPopover?.(); }
    this.#pop = { pop, scrim, outside, step: null };
    // inside a window or a sheet, Back closes the clock first (Step.js)
    if (this.closest('dialog, b-sheet')) this.#pop.step = opened({ el: pop, close: () => this.#close(false) });
    this.#key.setAttribute('aria-expanded', 'true');
    this.#paint();
    if (matchMedia('(pointer: coarse)').matches) { pop.tabIndex = -1; pop.focus({ preventScroll: true }); }
    else this.#ui.hour.focus({ preventScroll: true });
  }

  #take() {
    this.#store(format(this.#time.hour, this.#time.minute));
    this.#label();
    this.#close(true);
  }

  #close(refocus) {
    if (!this.#pop) return;
    const { pop, scrim, outside, step: entry } = this.#pop;
    this.#pop = null; this.#ui = null;
    document.removeEventListener('pointerdown', outside, true);
    pop.remove(); scrim.remove();
    entry?.done();
    this.#key.setAttribute('aria-expanded', 'false');
    if (refocus) this.#key.focus({ preventScroll: true });
  }
}

customElements.define('b-clockpick', BClockPick);
