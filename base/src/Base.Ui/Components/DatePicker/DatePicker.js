// <b-date>: the date picker of the base over a real <input type="date"> (CODE-06). The input stays the form's value (ISO, yyyy-mm-dd, under its own name) and works alone; with script it becomes a hidden field
// and the button in the look of a field, written by the server, shows the day in the language of the PAGE (<html lang>, never the browser's: de 19.12.2026, en 19 Dec 2026) with a calendar icon. The button opens a month calendar (a popover
// on a wide screen, a sheet from below on a phone). Keyboard in the calendar: arrows move by a day or a week, Page keys by a month, Home and End to the ends of the week, Enter or Space chooses, Escape closes and
// the focus goes back to the button. With data-range (two inputs, the ISO names of a from and a to) ONE field and ONE calendar choose a range: the first press is the start, the second the end (an end before the
// start swaps), the days between show as a set-in band, a hover previews it, and the two values are written when the end is picked or Clear is pressed. The words (previous, next, clear, empty) come from data- attributes written by the server; names of months and days come from Intl in the page's language.
import { h, icon, nextId, word } from './dom.js';

const pad = (n) => String(n).padStart(2, '0');
const isWide = () => matchMedia('(min-width: 600px)').matches;
const NUMERIC = ['de'];                       // languages that write a day as 19.12.2026; every other language writes the month as a short name (19 Dec 2026)

const parse = (text) => {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(text || '');
  if (!m) return null;
  const date = new Date(Date.UTC(+m[1], +m[2] - 1, +m[3]));
  return date.getUTCFullYear() === +m[1] && date.getUTCMonth() === +m[2] - 1 && date.getUTCDate() === +m[3] ? date : null;
};
const toIso = (date) => `${date.getUTCFullYear()}-${pad(date.getUTCMonth() + 1)}-${pad(date.getUTCDate())}`;
const addDays = (date, n) => new Date(date.getTime() + n * 86400000);
const addMonths = (date, n) => {              // the same day of another month, or its last day when that month is shorter
  const first = new Date(Date.UTC(date.getUTCFullYear(), date.getUTCMonth() + n, 1));
  const last = new Date(Date.UTC(first.getUTCFullYear(), first.getUTCMonth() + 1, 0)).getUTCDate();
  return new Date(Date.UTC(first.getUTCFullYear(), first.getUTCMonth(), Math.min(date.getUTCDate(), last)));
};
const today = () => { const now = new Date(); return new Date(Date.UTC(now.getFullYear(), now.getMonth(), now.getDate())); };

const language = () => (document.documentElement.lang || 'en').trim() || 'en';
const formatter = (options) => {
  const lang = language(), tag = lang.toLowerCase() === 'en' ? 'en-GB' : lang;
  try { return new Intl.DateTimeFormat(tag, { ...options, timeZone: 'UTC' }); } catch { return new Intl.DateTimeFormat('en-GB', { ...options, timeZone: 'UTC' }); }
};
const dayFormat = (months) => (months && !NUMERIC.includes(language().slice(0, 2).toLowerCase())
  ? { format: (d) => `${d.getUTCDate()} ${months[d.getUTCMonth()]} ${d.getUTCFullYear()}` }
  : language().toLowerCase() === 'en' ? { format: (d) => `${d.getUTCDate()} ${new Intl.DateTimeFormat('en-US', { month: 'short', timeZone: 'UTC' }).format(d)} ${d.getUTCFullYear()}` }      // en-GB says "Sept", the server "Sep"
  : formatter(NUMERIC.includes(language().slice(0, 2).toLowerCase()) ? { day: '2-digit', month: '2-digit', year: 'numeric' } : { day: 'numeric', month: 'short', year: 'numeric' }));
// data-day (WhenRow): "Do, 24. Dez" / "Thu, 24 Dec", the year only when it is not this one, as the server writes it (DateRange.ShortDay): no dot after the short weekday and month
const plain = (text) => text.replace(/\.$/, '');
const shortDay = (date, months) => {
  const de = language().slice(0, 2).toLowerCase() === 'de', year = date.getUTCFullYear() === new Date().getFullYear() ? '' : ` ${date.getUTCFullYear()}`;
  const month = months ? months[date.getUTCMonth()] : (language().toLowerCase() === 'en' ? new Intl.DateTimeFormat('en-US', { month: 'short', timeZone: 'UTC' }) : formatter({ month: 'short' })).format(date);
  return `${plain(formatter({ weekday: 'short' }).format(date))}, ${date.getUTCDate()}${de ? '.' : ''} ${plain(month)}${year}`;
};

class BDate extends HTMLElement {
  #input = null;       // the field's input; in a range the "from" input
  #to = null;          // a range's "to" input, or null
  #anchor = null;      // a range: the first day pressed (waiting for the end), or null
  #hover = null;       // a range: the day under the pointer or the focus while the end is awaited
  #button = null;
  #valueEl = null;
  #ui = null;          // the open calendar and what belongs to it, or null
  #view = null;        // the first day of the month shown
  #focus = null;       // the day that holds the focus in the grid

  // the button and its words are written by the server (DateRange); here they are only wired, and nothing on the page changes. The button takes the input's id, so the label of the field names it;
  // the inputs stay in the form as hidden fields with the ISO value and the name (the stylesheet hides them from the first paint)
  connectedCallback() {
    if (this.#button) return;
    const inputs = this.querySelectorAll('input');
    const input = inputs[0], button = this.querySelector('.bd-button');
    if (!input || !button) return;
    this.#input = input;
    this.#button = button;
    this.#valueEl = button.querySelector('.bd-value');
    if (this.hasAttribute('data-range') && inputs[1]) { this.#to = inputs[1]; inputs[1].type = 'hidden'; inputs[1].addEventListener('change', () => this.#paint()); }
    button.id = input.id || nextId('bd');
    button.disabled = input.disabled;
    button.setAttribute('aria-haspopup', 'dialog');
    button.setAttribute('aria-expanded', 'false');
    input.removeAttribute('id');
    input.type = 'hidden';
    button.addEventListener('click', () => (this.#ui ? this.#close(true) : this.#show()));
    button.addEventListener('keydown', (e) => { if (e.key === 'ArrowDown' && !this.#ui) { e.preventDefault(); this.#show(); } });
    input.addEventListener('change', () => this.#paint());
    if (input.value !== input.defaultValue || (this.#to && this.#to.value !== this.#to.defaultValue)) this.#paint();      // a browser that restored the form
    if (input.autofocus) button.focus();
  }

  disconnectedCallback() { this.#close(false); }

  get #months() { return this.dataset.months?.split(','); }

  #rangeText(s, e) {
    const full = dayFormat(this.#months);
    if (s && e && toIso(s) === toIso(e)) return full.format(s);
    if (s && e && s.getUTCFullYear() === e.getUTCFullYear() && s.getUTCMonth() === e.getUTCMonth()) {
      if (NUMERIC.includes(language().slice(0, 2).toLowerCase())) return `${s.getUTCDate()}.–${e.getUTCDate()}.${pad(e.getUTCMonth() + 1)}.${e.getUTCFullYear()}`;
      return `${s.getUTCDate()} – ${full.format(e)}`;
    }
    return `${s ? full.format(s) : '…'} – ${e ? full.format(e) : '…'}`;
  }

  // the value, with the field's name before it when the page says so ("Due: any"; the label element stays for a screen reader)
  #fill(text) {
    const prefix = this.dataset.prefix;
    this.#valueEl.replaceChildren(...(prefix ? [h('span', { class: 'bd-prefix', text: prefix + ': ' }), h('span', { class: 'bd-v', text })] : [text]));
  }

  #paint() {
    if (this.#to) {
      const s = parse(this.#input.value), e = parse(this.#to.value);
      this.#fill(s || e ? this.#rangeText(s, e) : word(this, 'empty'));
      if (this.dataset.label) {                                    // a field of a filter bar: the whole text is the title and what a screen reader hears
        const button = this.#valueEl.parentElement, full = s || e ? this.dataset.label + ': ' + this.#rangeText(s, e) : this.dataset.label;
        for (const name of ['title', 'aria-label']) button.setAttribute(name, full);
      }
      this.#valueEl.classList.toggle('none', !s && !e);
      return;
    }
    const date = parse(this.#input.value);
    this.#fill(date ? (this.hasAttribute('data-day') ? shortDay(date, this.#months) : dayFormat(this.#months).format(date)) : word(this, 'empty'));
    this.#valueEl.classList.toggle('none', !date);
  }

  #set(date) {
    this.#input.value = date ? toIso(date) : '';
    this.#paint();
    this.#input.dispatchEvent(new Event('input', { bubbles: true }));
    this.#input.dispatchEvent(new Event('change', { bubbles: true }));
  }

  #setRange(a, b) {                              // both values are written first, then ONE change is sent (the bar applies once)
    const [lo, hi] = a && b && toIso(a) > toIso(b) ? [b, a] : [a, b];
    this.#input.value = lo ? toIso(lo) : '';
    this.#to.value = hi ? toIso(hi) : '';
    this.#paint();
    this.#to.dispatchEvent(new Event('input', { bubbles: true }));
    this.#to.dispatchEvent(new Event('change', { bubbles: true }));
  }

  // a range: [first day, last day] as ISO text of the choice, of the pending choice with the hover, or null
  #bounds() {
    if (!this.#to) return null;
    if (this.#anchor) { const a = toIso(this.#anchor), b = this.#hover ? toIso(this.#hover) : a; return a <= b ? [a, b] : [b, a]; }
    const s = parse(this.#input.value), e = parse(this.#to.value);
    if (!s && !e) return null;
    const a = toIso(s || e), b = toIso(e || s);
    return a <= b ? [a, b] : [b, a];
  }

  #band() {
    const b = this.#bounds();
    for (const td of this.#ui.body.querySelectorAll('.mg-cell')) {
      const iso = td.firstElementChild.dataset.iso, start = !!b && iso === b[0], end = !!b && iso === b[1];
      td.classList.toggle('rs', start); td.classList.toggle('re', end); td.classList.toggle('in', !!b && iso > b[0] && iso < b[1]);
      td.firstElementChild.setAttribute('aria-pressed', start || end ? 'true' : 'false');
    }
  }

  #place() {
    if (!this.#ui) return;
    const pop = this.#ui.pop;
    if (!isWide()) { pop.style.left = pop.style.top = pop.style.width = ''; pop.style.bottom = ''; return; }   // the sheet: the stylesheet places it
    const r = this.#button.getBoundingClientRect(), gap = 8, margin = 8;
    const width = Math.min(Math.max(r.width, 352), innerWidth - margin * 2);
    pop.style.width = width + 'px';
    pop.style.left = Math.max(margin, Math.min(r.left, innerWidth - width - margin)) + 'px';
    pop.style.top = '0'; pop.style.bottom = '';
    const need = pop.offsetHeight, below = innerHeight - r.bottom - gap - margin, above = r.top - gap - margin;
    if (need <= below || below >= above) pop.style.top = r.bottom + gap + 'px';
    else { pop.style.top = 'auto'; pop.style.bottom = innerHeight - r.top + gap + 'px'; }
  }

  #render() {
    const { title, body } = this.#ui, view = this.#view, chosen = this.#to ? null : parse(this.#input.value), now = today();
    title.textContent = formatter({ month: 'long', year: 'numeric' }).format(view);
    const lead = (view.getUTCDay() + 6) % 7;                        // the week starts on Monday, as the base's month grid does
    const start = addDays(view, -lead);
    const weekday = formatter({ weekday: 'short' });
    const head = h('tr', {}, [0, 1, 2, 3, 4, 5, 6].map((i) => h('th', { scope: 'col', text: weekday.format(addDays(new Date(Date.UTC(2024, 0, 1)), i)) })));
    const last = new Date(Date.UTC(view.getUTCFullYear(), view.getUTCMonth() + 1, 0)).getUTCDate();
    const weeks = Math.ceil((lead + last) / 7), focusIso = toIso(this.#focus);
    const rows = [], min = this.#input.getAttribute('min'), max = this.#input.getAttribute('max');
    for (let w = 0; w < weeks; w++) {
      const cells = [];
      for (let i = 0; i < 7; i++) {
        const day = addDays(start, w * 7 + i), iso = toIso(day), inMonth = day.getUTCMonth() === view.getUTCMonth();
        const isChosen = chosen && toIso(chosen) === iso, isToday = toIso(now) === iso;
        const label = dayFormat(this.#months).format(day), off = !!((min && iso < min) || (max && iso > max));       // min and max of the input (ISO text compares like dates)
        const button = h('button', {
          class: 'mg-day', type: 'button', 'data-iso': iso, tabindex: iso === focusIso ? '0' : '-1', 'aria-label': label,
          'aria-pressed': isChosen ? 'true' : 'false', 'aria-current': isToday ? 'date' : null, disabled: off,
        }, h('span', { class: 'mg-num', text: String(day.getUTCDate()) }));
        cells.push(h('td', { class: 'mg-cell' + (inMonth ? '' : ' out') + (isToday ? ' today' : '') + (isChosen ? ' sel' : '') }, button));
      }
      rows.push(h('tr', {}, cells));
    }
    body.replaceChildren(h('table', { class: 'mgrid pick', 'aria-label': title.textContent }, h('thead', {}, head), h('tbody', {}, rows)));
    if (this.#to) this.#band();
  }

  #moveFocus(date) {
    this.#focus = date;
    if (date.getUTCMonth() !== this.#view.getUTCMonth() || date.getUTCFullYear() !== this.#view.getUTCFullYear()) this.#view = new Date(Date.UTC(date.getUTCFullYear(), date.getUTCMonth(), 1));
    this.#render();
    this.#ui.body.querySelector(`[data-iso="${toIso(date)}"]`)?.focus();
  }

  #step(months) {
    const next = addMonths(this.#focus, months);
    this.#moveFocus(next);
  }

  #onKey(e) {
    const keys = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -7, ArrowDown: 7 };
    if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); this.#close(true); return; }
    if (e.key === 'Tab') { this.#close(true); return; }
    if (!e.target.closest('.mg-day')) return;
    if (e.key in keys) { e.preventDefault(); this.#moveFocus(addDays(this.#focus, keys[e.key])); }
    else if (e.key === 'PageDown') { e.preventDefault(); this.#step(e.shiftKey ? 12 : 1); }
    else if (e.key === 'PageUp') { e.preventDefault(); this.#step(e.shiftKey ? -12 : -1); }
    else if (e.key === 'Home') { e.preventDefault(); this.#moveFocus(addDays(this.#focus, -((this.#focus.getUTCDay() + 6) % 7))); }
    else if (e.key === 'End') { e.preventDefault(); this.#moveFocus(addDays(this.#focus, 6 - ((this.#focus.getUTCDay() + 6) % 7))); }
  }

  #close(refocus) {
    if (!this.#ui) return;
    const { pop, scrim, off } = this.#ui;
    this.#ui = null; this.#anchor = null; this.#hover = null;
    pop.remove(); if (scrim) scrim.remove(); off();
    this.classList.remove('open');
    this.#button.setAttribute('aria-expanded', 'false');
    if (refocus) this.#button.focus();
  }

  #show() {
    if (this.#ui || this.#button.disabled) return;
    const phone = !isWide();
    const chosen = parse(this.#input.value) || (this.#to ? parse(this.#to.value) : null), start = chosen || today();
    this.#anchor = null; this.#hover = null;
    this.#view = new Date(Date.UTC(start.getUTCFullYear(), start.getUTCMonth(), 1));
    this.#focus = start;
    const label = document.querySelector(`label[for="${CSS.escape(this.#button.id)}"]`)?.textContent || '';
    const title = h('div', { class: 'bd-title', 'aria-live': 'polite' });
    const prev = h('button', { class: 'btn icon-only', type: 'button', 'aria-label': word(this, 'prev') }, icon(this, 'left'));
    const next = h('button', { class: 'btn icon-only', type: 'button', 'aria-label': word(this, 'next') }, icon(this, 'right'));
    const body = h('div', { class: 'bd-body' });
    const clear = h('button', { class: 'btn ghost', type: 'button', text: word(this, 'clear') });
    const pop = h('div', { class: 'dd-list bd-pop', role: 'dialog', 'aria-label': label },
      phone ? h('div', { class: 'dd-title', text: label }) : null,
      h('div', { class: 'bd-head' }, prev, title, next), body, h('div', { class: 'bd-foot' }, clear));
    const scrim = phone ? h('div', { class: 'dd-scrim' }) : null;
    prev.addEventListener('click', () => { this.#view = addMonths(this.#view, -1); this.#focus = addMonths(this.#focus, -1); this.#render(); });
    next.addEventListener('click', () => { this.#view = addMonths(this.#view, 1); this.#focus = addMonths(this.#focus, 1); this.#render(); });
    clear.addEventListener('click', () => { if (this.#to) this.#setRange(null, null); else this.#set(null); this.#close(true); });
    body.addEventListener('click', (e) => {
      const day = e.target.closest('.mg-day');
      if (!day) return;
      const date = parse(day.dataset.iso);
      if (!this.#to) { this.#set(date); this.#close(true); }
      else if (!this.#anchor) { this.#anchor = date; this.#hover = null; this.#moveFocus(date); }                // the first press is the start
      else { const start = this.#anchor; this.#setRange(start, date); this.#close(true); }                      // the second is the end (an end before the start swaps)
    });
    if (this.#to) {                                                    // the band follows the pointer and the focus while the end is awaited
      const follow = (e) => { const day = e.target.closest?.('.mg-day'); if (day && this.#anchor && this.#ui) { this.#hover = parse(day.dataset.iso); this.#band(); } };
      body.addEventListener('pointerover', follow); body.addEventListener('focusin', follow);
    }
    pop.addEventListener('keydown', (e) => this.#onKey(e));
    // the ground behind the sheet takes the whole press, so the click does not fall on what lies under it (as in Dropdown.js)
    const outside = (e) => { if (e.target !== scrim && !pop.contains(e.target) && !this.#button.contains(e.target)) this.#close(false); };
    scrim?.addEventListener('click', () => this.#close(false));
    const reposition = (e) => { if (!e || !pop.contains(e.target)) this.#place(); };
    document.addEventListener('pointerdown', outside, true);
    addEventListener('resize', reposition); addEventListener('scroll', reposition, true);
    const off = () => { document.removeEventListener('pointerdown', outside, true); removeEventListener('resize', reposition); removeEventListener('scroll', reposition, true); };
    this.#ui = { pop, scrim, title, body, off };
    // in the top layer (a popover), inside the dialog when the field stands in one, as the dropdown's list: a modal dialog makes everything outside it inert and covers it
    for (const el of [scrim, pop]) if (el && el.showPopover) el.setAttribute('popover', 'manual');
    (this.closest('dialog') || document.body).append(...(scrim ? [scrim] : []), pop);
    for (const el of [scrim, pop]) if (el && el.showPopover) el.showPopover();
    this.classList.add('open');
    this.#button.setAttribute('aria-expanded', 'true');
    this.#render();
    this.#place();
    body.querySelector(`[data-iso="${toIso(this.#focus)}"]`)?.focus();
  }
}

customElements.define('b-date', BDate);
