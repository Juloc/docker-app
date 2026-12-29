// <b-date>: the date field of the base over a real <input type="date"> (CODE-06). The native input stays the form's value (ISO, yyyy-mm-dd, under its own name) and works alone; with script it is hidden and the
// server's own markup is the field: a text input a person types into, with a calendar key at its end (.bd-text, .bd-key), or in a narrow place (a filter bar, the row of a day and its times) a button with the day (.bd-button).
// Typing (DateText.js): 24.12.2026, 24.12.26, 24.12., 24122026, 241226, 2026-12-24, 24 Dec 2026. Enter or leaving the field writes the day in the usual way of the PAGE's language (<html lang>, never the browser's). A text that is no
// day, or one outside min and max, stays as it was typed, a sentence at the field says so and the form is not sent: another day is never stored without a word. An empty field is no day. The text input has no name, so it is never sent.
// The calendar (a popover on a wide screen, a sheet from below on a phone) has three views of ONE size (six weeks are always drawn, the other two lie on the same place): the days, the twelve months of a year, 24 years; the title goes
// one up, a choice one down. A touch on a phone opens it from the field, and it then holds the field to type in; so does the calendar of a narrow button. Keyboard: arrows, Page keys, Home and End, Enter or Space chooses, Escape goes a
// view back and then closes; the focus returns to the field.
// With data-range (two inputs, a from and a to) there are two texts and ONE calendar: the first press is the start, the second the end (an end before the start swaps), the days between show as a set-in band, a hover previews it; both
// values are written together. The words come from data- attributes written by the server; names of months and days from Intl. The marks of the picked days lie in classes, never in inline style (CSP).
import { h, icon, nextId, onlyCloses, word } from './dom.js';
import { opened } from './Step.js';
import { outside as beyond, readDate, sixWeeks, yearPage, YEARS } from './DateText.js';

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
const WEEK = [0, 1, 2, 3, 4, 5, 6];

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

// the words of the field in one attribute (DateRange.OpenPicker): the order is the server's
const WORDS = ['open', 'type', 'months', 'years', 'prevYear', 'nextYear', 'prevYears', 'nextYears', 'wrong', 'none', 'early', 'late', 'order', 'today'];
const touchPhone = () => !isWide() && matchMedia('(pointer: coarse)').matches;      // a finger on a small screen: a touch on the field opens the calendar instead of the keyboard
const VIEWS = ['days', 'months', 'years'];
const NARROW = 352;                           // the width of the calendar at a narrow field and beside one

class BDate extends HTMLElement {
  #native = [];        // the hidden inputs that hold the value: one, or the from and the to of a range
  #texts = [];         // the text inputs in the field, as many (none when the field is a button)
  #chip = null;        // the button of a narrow field, or null
  #key = null;         // the calendar key of a text field, or null
  #bad = null;         // what was typed and cannot be used: { texts, error, at }, or null
  #note = null;        // the sentence at the field, or null
  #anchor = null;      // a range: the first day pressed (waiting for the end), or null
  #hover = null;       // a range: the day under the pointer or the focus while the end is awaited
  #ui = null;          // the open calendar and what belongs to it, or null
  #mode = 'days';      // the view of the calendar
  #view = null;        // the first day of the month shown
  #focus = null;       // the day that holds the focus in the grid
  #words = {};
  #off = null;

  // the field is written finished by the server (DateRange); here it is only wired, and nothing on the page changes. The visible control takes the input's id, so the label of the field names it;
  // the inputs stay in the form as hidden fields with the ISO value and the name (the stylesheet hides them from the first paint)
  connectedCallback() {
    if (this.#native.length) return this.#listen();
    const inputs = [...this.querySelectorAll(':scope > input:not(.bd-text)')];
    this.#texts = [...this.querySelectorAll(':scope > .bd-text')];
    this.#chip = this.querySelector(':scope > .bd-button');
    this.#key = this.querySelector(':scope > .bd-key');
    const open = this.hasAttribute('data-open');          // the calendar stands in its card (CalendarPick)
    if (!inputs.length || !(open || this.#chip || this.#texts.length)) return;
    this.#native = this.hasAttribute('data-range') ? inputs.slice(0, 2) : inputs.slice(0, 1);
    (this.dataset.words || '').split('|').forEach((text, i) => { this.#words[WORDS[i]] = text; });
    let changed = false;
    this.#native.forEach((input, i) => {
      const seen = this.#texts[i] ?? (i ? null : this.#chip);
      if (seen) { seen.id = input.id || nextId('bd'); seen.disabled = input.disabled; input.removeAttribute('id'); }
      changed ||= input.value !== input.defaultValue;                    // a browser that restored the form
      input.type = 'hidden';
      input.addEventListener('change', () => { this.#bad = null; this.#paint(); });
    });
    if (this.#key) this.#key.disabled = this.#texts[0].disabled;
    if (open) { this.#show(true); return; }
    for (const el of [this.#chip ?? this.#key]) {
      el.setAttribute('aria-haspopup', 'dialog');
      el.setAttribute('aria-expanded', 'false');
      el.addEventListener('click', () => (this.#ui ? this.#close(true) : this.#show()));
    }
    this.#chip?.addEventListener('keydown', (e) => { if (e.key === 'ArrowDown' && !this.#ui) { e.preventDefault(); this.#show(); } });
    this.#texts.forEach((text, i) => this.#wire(text, i));
    this.#listen();
    if (changed) this.#paint();
    if (this.#texts.includes(document.activeElement) && !document.activeElement.readOnly) document.activeElement.select();          // a dialog gave the focus before this ran
    if (this.#native[0].autofocus) this.#seen.focus();
  }

  disconnectedCallback() { this.#close(false); this.#off?.(); this.#off = null; }

  // a form with a text that is no day is not sent; what was typed just before a key of the page sends it is read first
  #listen() {
    if (this.#off || !this.#texts.length && !this.#chip) return;
    const send = (e) => {
      if (e.target !== this.#native[0]?.form || e.submitter?.formNoValidate) return;
      if (this.#texts.length && this.#texts.includes(document.activeElement)) this.#commit(this.#typed());
      if (!this.#bad) return;
      e.preventDefault(); e.stopImmediatePropagation();
      this.#seen.focus();
    };
    const touch = matchMedia('(min-width: 600px)'), kind = () => { for (const t of this.#texts) t.readOnly = touchPhone(); };
    document.addEventListener('submit', send, true);
    touch.addEventListener('change', kind);
    kind();
    this.#off = () => { document.removeEventListener('submit', send, true); touch.removeEventListener('change', kind); };
  }

  get #seen() { return this.#chip ?? this.#texts[0]; }
  // today as the server wrote it (CalendarPick, in the person's zone), else the browser's
  get #today() { return parse(this.dataset.today) ?? today(); }
  get #weekStart() { return +(this.dataset.week ?? 1); }          // the day the week starts on, 0 Sunday ... 6 Saturday
  get #months() { return this.dataset.months?.split(','); }
  get #range() { return this.#native.length > 1; }
  #limits(i = 0) { const input = this.#native[i]; return { min: input.getAttribute('min') || '', max: input.getAttribute('max') || '' }; }
  #typed() { return this.#texts.map((t) => t.value); }
  #full(date) { return date ? dayFormat(this.#months).format(date) : ''; }

  // ---- typing ----

  // a text of the field, or one inside the calendar (`inside`)
  #wire(text, i, inside = false) {
    let fresh = true;                                              // the first press marks the whole day (also in a field a dialog gave the focus), the next one sets the cursor
    text.addEventListener('focus', () => { fresh = true; if (!text.readOnly) text.select(); });
    text.addEventListener('click', () => {
      if (text.readOnly) { if (!text.disabled && !this.#ui) this.#show(); return; }
      if (fresh) setTimeout(() => { if (text.selectionStart === text.selectionEnd) text.select(); });          // a press on a marked text takes the mark away only after this event
      fresh = false;
    });
    // the page hears of a day, not of single letters: the hidden input says "input" and "change" once a day is chosen
    text.addEventListener('input', (e) => { e.stopPropagation(); fresh = false; this.#follow(text.value, i); if (inside) this.#ui.typed = true; });
    text.addEventListener('change', (e) => e.stopPropagation());
    text.addEventListener('keydown', (e) => {
      if (text.readOnly) { if (['Enter', ' ', 'ArrowDown'].includes(e.key)) { e.preventDefault(); this.#show(); } return; }
      if (e.key === 'Escape' && this.#ui && !inside) { e.preventDefault(); e.stopPropagation(); this.#close(true); }
      else if (e.key === 'Enter') {
        const texts = inside ? this.#ui.texts.map((t) => t.value) : this.#typed();
        if (!this.#commit(texts, inside)) e.preventDefault();
        else if (this.#ui) { e.preventDefault(); this.#close(true); }
      } else if (e.key === 'ArrowDown' && !e.altKey && !e.shiftKey) { e.preventDefault(); if (this.#ui) this.#enter(); else this.#show(); }
    });
    if (!inside) text.addEventListener('blur', (e) => { if (!text.readOnly && !this.#texts.includes(e.relatedTarget)) this.#commit(this.#typed()); });
  }

  #read(text, i) {
    const names = (month) => Array.from({ length: 12 }, (_, m) => formatter({ month }).format(new Date(Date.UTC(2024, m, 1))));
    return readDate(text, { today: toIso(today()), ...this.#limits(i), months: [names('long'), names('short'), ...(this.#months ? [this.#months] : [])] });
  }

  // the calendar that is open goes along with what is typed
  #follow(text, i) {
    const read = this.#read(text, i);
    if (!this.#ui || !read.iso) return;
    this.#mode = 'days'; this.#anchor = null;
    this.#focus = parse(read.iso);
    this.#view = new Date(Date.UTC(this.#focus.getUTCFullYear(), this.#focus.getUTCMonth(), 1));
    this.#ui.mark = read.iso;
    this.#render();
  }

  // reads the texts and stores the days; false when one of them cannot be used (nothing is stored then, the text stays and the field says why)
  #commit(texts, inside = false) {
    // nothing typed: a stored day stays, also one the limits would refuse today
    if (!this.#bad && texts.every((text, i) => text === this.#full(parse(this.#native[i].value)))) return true;
    const days = texts.map((text, i) => this.#read(text, i));
    let at = days.findIndex((d) => d.error), error = days[at]?.error;
    if (at < 0 && this.#range && days[0].iso && days[1].iso && days[0].iso > days[1].iso) { at = 1; error = 'order'; }
    if (error) {
      const say = this.#words[error].replace('{date}', this.#full(parse(this.#limits(at)[error === 'late' ? 'max' : 'min']))).replace('{example}', this.#full(parse(`${today().getUTCFullYear()}-12-24`)));
      if (inside && this.#ui) { this.#ui.say(say, at); return false; }
      this.#bad = { texts, say, at };
      this.#paint();
      return false;
    }
    this.#store(days.map((d) => d.iso));
    return true;
  }

  // the days as ISO texts (empty: none): the hidden inputs first, then ONE pair of events, so the page applies once; nothing when nothing changed
  #store(days) {
    const changed = this.#native.some((input, i) => input.value !== days[i]);
    this.#bad = null;
    this.#native.forEach((input, i) => { input.value = days[i]; });
    this.#paint();
    if (!changed) return;
    const last = this.#native.at(-1);
    last.dispatchEvent(new Event('input', { bubbles: true }));
    last.dispatchEvent(new Event('change', { bubbles: true }));
  }

  // ---- the field ----

  #rangeText(s, e) {
    const full = dayFormat(this.#months);
    if (s && e && toIso(s) === toIso(e)) return full.format(s);
    if (s && e && s.getUTCFullYear() === e.getUTCFullYear() && s.getUTCMonth() === e.getUTCMonth()) {
      if (NUMERIC.includes(language().slice(0, 2).toLowerCase())) return `${s.getUTCDate()}.–${e.getUTCDate()}.${pad(e.getUTCMonth() + 1)}.${e.getUTCFullYear()}`;
      return `${s.getUTCDate()} – ${full.format(e)}`;
    }
    return `${s ? full.format(s) : '…'} – ${e ? full.format(e) : '…'}`;
  }

  #paint() {
    const [s, e] = this.#native.map((input) => parse(input.value));
    this.#texts.forEach((text, i) => {
      const value = this.#bad ? this.#bad.texts[i] : this.#full(i ? e : s);
      if (text.value !== value) text.value = value;
    });
    if (this.#chip) this.#paintChip(s, e);
    this.#say();
  }

  // the button: the value, with the field's name before it when the page says so ("Due: any"; the label element stays for a screen reader)
  #paintChip(s, e) {
    const some = s || e, value = this.#chip.querySelector('.bd-value'), prefix = this.dataset.prefix;
    const bad = this.#bad?.texts.filter(Boolean).join(' – ');
    const text = bad ? bad : this.#range ? (some ? this.#rangeText(s, e) : word(this, 'empty')) : s ? (this.hasAttribute('data-day') ? shortDay(s, this.#months) : this.#full(s)) : word(this, 'empty');
    value.replaceChildren(...(prefix ? [h('span', { class: 'bd-prefix', text: prefix + ': ' }), h('span', { class: 'bd-v', text })] : [text]));
    value.classList.toggle('none', !some && !bad);
    if (bad) this.#chip.setAttribute('aria-invalid', 'true'); else this.#chip.removeAttribute('aria-invalid');
    if (this.dataset.label) {                                      // a field of a filter bar: the whole text is the title and what a screen reader hears
      const full = bad ? this.dataset.label + ': ' + text + '. ' + this.#bad.say : some ? this.dataset.label + ': ' + text : this.dataset.label;
      for (const name of ['title', 'aria-label']) this.#chip.setAttribute(name, full);
    }
  }

  // the sentence under the field, in the look of an error the server says
  #say() {
    if (this.dataset.label) return;                                // a filter bar has no room for a sentence: its button says it (title), the calendar again
    const bad = this.#bad, box = this.closest('.field, .wp, .wr') ?? this;
    this.#texts.forEach((text, i) => { if (bad?.at === i) text.setAttribute('aria-invalid', 'true'); else if (this.#note) text.removeAttribute('aria-invalid'); });
    if (!bad) {
      if (!this.#note) return;
      for (const text of this.#chip ? [this.#chip] : this.#texts) text.setAttribute('aria-describedby', (text.getAttribute('aria-describedby') || '').split(' ').filter((id) => id && id !== this.#note.id).join(' '));
      this.#note.remove(); this.#note = null;
      if (!box.querySelector('.field-error')) box.classList.remove('invalid');
      return;
    }
    if (!this.#note) {
      this.#note = h('p', { class: 'field-error', id: nextId('bd-e'), role: 'alert' });
      box.append(this.#note);
      box.classList.add('invalid');
    }
    this.#note.replaceChildren(icon(this, 'alert'), h('span', { text: bad.say }));
    const text = this.#texts[bad.at] ?? this.#chip, ids = (text.getAttribute('aria-describedby') || '').split(' ').filter(Boolean);
    if (!ids.includes(this.#note.id)) text.setAttribute('aria-describedby', [...ids, this.#note.id].join(' '));
  }

  // ---- the calendar ----

  // a range: [first day, last day] as ISO text of the choice, of the pending choice with the hover, or null
  #bounds() {
    if (!this.#range) return null;
    if (this.#anchor) { const a = toIso(this.#anchor), b = this.#hover ? toIso(this.#hover) : a; return a <= b ? [a, b] : [b, a]; }
    const s = this.#native[0].value, e = this.#native[1].value;
    if (!s && !e) return null;
    const a = s || e, b = e || s;
    return a <= b ? [a, b] : [b, a];
  }

  #band() {
    const b = this.#bounds();
    for (const td of this.#ui.days.querySelectorAll('.mg-cell')) {
      const iso = td.firstElementChild.dataset.iso, start = !!b && iso === b[0], end = !!b && iso === b[1];
      td.classList.toggle('rs', start); td.classList.toggle('re', end); td.classList.toggle('in', !!b && iso > b[0] && iso < b[1]);
      td.firstElementChild.setAttribute('aria-pressed', start || end ? 'true' : 'false');
    }
  }

  #place() {
    if (!this.#ui || this.#ui.inline) return;
    const pop = this.#ui.pop;
    if (!isWide()) { pop.style.left = pop.style.top = pop.style.width = ''; pop.style.bottom = ''; return; }   // the sheet: the stylesheet places it
    const r = (this.#chip ?? this).getBoundingClientRect(), gap = 8, margin = 8;
    const width = Math.min(Math.max(r.width, NARROW), innerWidth - margin * 2);
    pop.style.width = width + 'px';
    pop.style.left = Math.max(margin, Math.min(r.left, innerWidth - width - margin)) + 'px';
    pop.style.top = '0'; pop.style.bottom = '';
    const need = pop.offsetHeight, below = innerHeight - r.bottom - gap - margin, above = r.top - gap - margin;
    // neither above nor below has room for the whole calendar (a field in the middle of a low window): it stands beside the field, so what is typed stays in sight; with no room there either it covers the field and holds the text itself, never cut at an edge
    if (need > below && need > above) {
      const right = r.right + gap, left = r.left - gap - NARROW, beside = right + NARROW + margin <= innerWidth ? right : left >= margin ? left : null;
      if (beside !== null) { pop.style.width = NARROW + 'px'; pop.style.left = beside + 'px'; }
      else { pop.style.width = Math.min(NARROW, innerWidth - margin * 2) + 'px'; this.#ui.row.hidden = false; }         // it covers the field: then it holds the text itself
      const tall = pop.offsetHeight;
      pop.style.top = Math.max(margin, Math.min(beside !== null ? r.top : below >= above ? r.bottom + gap : r.top - gap - tall, innerHeight - margin - tall)) + 'px';
    }
    else if (need <= below || below >= above) pop.style.top = r.bottom + gap + 'px';
    else { pop.style.top = 'auto'; pop.style.bottom = innerHeight - r.top + gap + 'px'; }
  }

  // the title, the arrows and the view; the days are always drawn (they give the calendar its size), the months and the years lie over them
  #render() {
    const ui = this.#ui, mode = this.#mode, year = this.#view.getUTCFullYear(), first = yearPage(year);
    const month = formatter({ month: 'long', year: 'numeric' }).format(this.#view);
    const title = mode === 'days' ? month : mode === 'months' ? String(year) : `${first} – ${first + YEARS - 1}`;
    const up = mode === 'days' ? this.#words.months : this.#words.years;
    ui.title.firstElementChild.textContent = title;
    ui.title.setAttribute('aria-label', mode === 'years' ? title : `${title}, ${up}`);
    ui.title.classList.toggle('top', mode === 'years');            // the last view: the title leads no further
    ui.title.setAttribute('aria-disabled', String(mode === 'years'));
    ui.now.textContent = mode === 'days' ? title : `${mode === 'months' ? this.#words.months : this.#words.years}, ${title}`;
    ui.prev.setAttribute('aria-label', mode === 'days' ? word(this, 'prev') : mode === 'months' ? this.#words.prevYear : this.#words.prevYears);
    ui.next.setAttribute('aria-label', mode === 'days' ? word(this, 'next') : mode === 'months' ? this.#words.nextYear : this.#words.nextYears);
    // no page is opened on which nothing can be chosen
    const { min, max } = this.#limits(), part = (months, size) => toIso(addMonths(this.#view, months)).slice(0, size);
    const held = document.activeElement;
    ui.prev.disabled = beyond(mode === 'days' ? part(-1, 7) : mode === 'months' ? part(-12, 4) : String(first - 1).padStart(4, '0'), min, '');
    ui.next.disabled = beyond(mode === 'days' ? part(1, 7) : mode === 'months' ? part(12, 4) : String(first + YEARS), '', max);
    this.#renderDays(month);
    ui.days.inert = mode !== 'days';
    ui.body.classList.toggle('more', mode !== 'days');
    ui.more.hidden = mode === 'days';
    if (mode !== 'days') this.#renderMore(mode, title, year, first);
    if (held?.disabled && ui.pop.contains(held)) this.#enter();
  }

  #renderDays(label) {
    const view = this.#view, chosen = this.#range ? null : this.#ui.mark ?? this.#native[0].value, now = toIso(this.#today), focus = toIso(this.#focus), full = dayFormat(this.#months);
    const weekday = formatter({ weekday: 'short' }), { min, max } = this.#limits(), start = this.#weekStart;          // the week starts on Monday, as the base's month grid does, unless the page says another day
    const head = h('tr', {}, WEEK.map((i) => h('th', { scope: 'col', text: weekday.format(addDays(new Date(Date.UTC(2023, 11, 31)), start + i)) })));
    const cells = sixWeeks(view.getUTCFullYear(), view.getUTCMonth() + 1, start).map((iso) => {
      const day = parse(iso), isChosen = chosen === iso, isToday = now === iso;
      const button = h('button', {
        class: 'mg-day', type: 'button', 'data-iso': iso, tabindex: iso === focus ? '0' : '-1', 'aria-label': full.format(day),
        'aria-pressed': isChosen ? 'true' : 'false', 'aria-current': isToday ? 'date' : null, disabled: !!((min && iso < min) || (max && iso > max)),       // ISO text compares like dates
      }, h('span', { class: 'mg-num', text: String(day.getUTCDate()) }), isToday ? h('span', { class: 'mg-today-word', 'aria-hidden': 'true', text: this.#words.today }) : null);
      return h('td', { class: 'mg-cell' + (day.getUTCMonth() === view.getUTCMonth() ? '' : ' out') + (isToday ? ' today' : '') + (isChosen ? ' sel' : '') }, button);
    });
    const rows = [0, 1, 2, 3, 4, 5].map((w) => h('tr', {}, cells.slice(w * 7, w * 7 + 7)));
    this.#ui.days.replaceChildren(h('table', { class: 'mgrid pick', 'aria-label': label }, h('thead', {}, head), h('tbody', {}, rows)));
    if (this.#range) this.#band();
  }

  // the twelve months of a year (three across) or 24 years (four across); a month or a year wholly outside min and max cannot be chosen
  #renderMore(mode, label, year, first) {
    const { min, max } = this.#limits(), months = mode === 'months', now = toIso(this.#today), picked = this.#bounds()?.[0] ?? this.#native[0].value;
    const name = formatter({ month: 'short' }), long = formatter({ month: 'long' });
    const cells = Array.from({ length: months ? 12 : YEARS }, (_, i) => {
      const at = months ? `${String(year).padStart(4, '0')}-${pad(i + 1)}` : String(first + i).padStart(4, '0'), date = new Date(Date.UTC(2024, i, 1));
      const text = months ? this.#months?.[i] ?? plain(name.format(date)) : String(first + i);
      const focused = months ? i === this.#view.getUTCMonth() : first + i === year;
      return h('button', {
        class: 'bd-part', type: 'button', 'data-part': at, tabindex: focused ? '0' : '-1', 'aria-label': months ? `${long.format(date)} ${year}` : text,
        'aria-pressed': String(!!picked && picked.startsWith(at)), 'aria-current': now.startsWith(at) ? 'date' : null, disabled: beyond(at, min, max), text,
      });
    });
    const { more } = this.#ui;
    more.className = 'bd-more ' + mode;
    more.setAttribute('aria-label', label);
    more.replaceChildren(...cells);
  }

  // a day of the field's limits: the focus never goes where nothing can be chosen
  #within(date) {
    const { min, max } = this.#limits(), iso = toIso(date);
    return min && iso < min ? parse(min) : max && iso > max ? parse(max) : date;
  }

  #go(date, mode = this.#mode) {
    this.#focus = this.#within(date);
    this.#view = new Date(Date.UTC(this.#focus.getUTCFullYear(), this.#focus.getUTCMonth(), 1));
    this.#mode = mode;
    this.#render();
  }

  // looking around goes anywhere; the day with the focus keeps its place in the month and stays inside the limits
  #shift(months) {
    this.#view = addMonths(this.#view, months);
    this.#focus = this.#within(addMonths(this.#focus, months));
    const held = this.#ui.body.contains(document.activeElement);   // the control with the focus is written again
    this.#render();
    if (held) this.#enter();
  }

  // the focus into the view that is shown
  #enter() {
    const { days, more } = this.#ui, box = this.#mode === 'days' ? days : more;
    (box.querySelector('[tabindex="0"]:not(:disabled)') ?? box.querySelector('button:not(:disabled)') ?? this.#ui.title).focus();
  }

  // a swipe sideways turns the page, as the arrows do; the press that ends it chooses no day
  #swipe(area) {
    let from = null, swiped = false;
    area.addEventListener('pointerdown', (e) => { from = { x: e.clientX, y: e.clientY }; swiped = false; });
    area.addEventListener('pointerup', (e) => {
      if (!from) return;
      const dx = e.clientX - from.x, dy = e.clientY - from.y;
      from = null;
      if (Math.abs(dx) < 48 || Math.abs(dx) < Math.abs(dy) * 1.5) return;
      swiped = true;
      this.#turn(dx < 0 ? 1 : -1);
    });
    area.addEventListener('pointercancel', () => { from = null; });
    area.addEventListener('click', (e) => { if (swiped) { swiped = false; e.stopPropagation(); e.preventDefault(); } }, true);
  }

  #moveFocus(date) { this.#go(date); this.#enter(); }

  #turn(way) { this.#shift(way * (this.#mode === 'days' ? 1 : this.#mode === 'months' ? 12 : 12 * YEARS)); }

  // one view up (the title) or down (Escape, a choice)
  #open(mode) { this.#mode = mode; this.#render(); this.#enter(); }

  #choosePart(part) {
    const [year, month] = part.split('-').map(Number), day = this.#focus.getUTCDate();
    const m = month ? month - 1 : this.#view.getUTCMonth(), last = new Date(Date.UTC(year, m + 1, 0)).getUTCDate();
    this.#go(new Date(Date.UTC(year, m, Math.min(day, last))), month ? 'days' : 'months');
    this.#enter();
  }

  #onKey(e) {
    if (!this.#ui) return;                                         // the text's own Enter closed it
    const typing = this.#ui.texts.includes(e.target);
    if (e.key === 'Escape') {
      if (this.#ui.inline && this.#mode === 'days') return;          // the card's own Escape
      e.preventDefault(); e.stopPropagation();
      if (this.#mode === 'days') this.#close(true); else this.#open(VIEWS[VIEWS.indexOf(this.#mode) - 1]);
      return;
    }
    if (e.key === 'Tab' && !this.#ui.inline) {                     // past the first or the last control the calendar closes and the focus goes on from the field
      const all = [...this.#ui.pop.querySelectorAll('button, input')].filter((el) => !el.disabled && el.tabIndex >= 0 && !el.closest('[inert], [hidden]'));
      if (e.target === (e.shiftKey ? all[0] : all.at(-1))) this.#close(true, true);
      return;
    }
    if (typing) return;
    const part = e.target.closest('.bd-part');
    if (part) { this.#onPartKey(e); return; }
    if (!e.target.closest('.mg-day')) return;
    const keys = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -7, ArrowDown: 7 }, weekday = (this.#focus.getUTCDay() - this.#weekStart + 7) % 7;
    const to = e.key in keys ? addDays(this.#focus, keys[e.key]) : e.key === 'PageDown' ? addMonths(this.#focus, e.shiftKey ? 12 : 1) : e.key === 'PageUp' ? addMonths(this.#focus, e.shiftKey ? -12 : -1)
      : e.key === 'Home' ? addDays(this.#focus, -weekday) : e.key === 'End' ? addDays(this.#focus, 6 - weekday) : null;
    if (to) { e.preventDefault(); this.#moveFocus(to); }
  }

  #onPartKey(e) {
    const months = this.#mode === 'months', across = months ? 3 : 4, keys = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -across, ArrowDown: across, PageUp: months ? -12 : -YEARS, PageDown: months ? 12 : YEARS };
    const y = this.#view.getUTCFullYear(), m = this.#view.getUTCMonth(), at = months ? m : y - yearPage(y), size = months ? 12 : YEARS;
    const by = keys[e.key] ?? (e.key === 'Home' ? -at : e.key === 'End' ? size - 1 - at : null);
    if (by === null) return;
    e.preventDefault();
    const { min, max } = this.#limits(), n = months ? by : by * 12;
    if (beyond(toIso(addMonths(this.#view, n)).slice(0, months ? 7 : 4), min, max)) return;          // nothing can be chosen there
    this.#shift(n);
  }

  #close(refocus, keep = false) {
    if (!this.#ui || this.#ui.inline) return;
    const { pop, scrim, off, texts, typed, step } = this.#ui, left = keep && typed ? texts.map((t) => t.value) : null;
    this.#ui = null; this.#anchor = null; this.#hover = null; this.#mode = 'days';
    pop.remove(); if (scrim) scrim.remove(); off(); step?.done();
    this.classList.remove('open');
    (this.#chip ?? this.#key).setAttribute('aria-expanded', 'false');
    if (left) this.#commit(left);
    if (refocus) this.#seen.focus();
  }

  // the texts inside the calendar: where the field itself is a button, and on a phone, where a touch on the field opens the calendar
  #typeRow() {
    const label = (i) => (this.#range ? this.#native[i].getAttribute('aria-label') : this.#words.type);
    const texts = this.#native.map((input, i) => h('input', {
      class: 'input', type: 'text', inputmode: 'decimal', autocomplete: 'off', spellcheck: 'false', enterkeyhint: 'done', 'aria-label': label(i), placeholder: label(i),
      value: this.#bad ? this.#bad.texts[i] : this.#full(parse(input.value)),
    }));
    texts.forEach((text, i) => this.#wire(text, i, true));
    return texts;
  }

  // the calendar of a field, drawn when it opens
  #draw(phone, inside) {
    const label = document.querySelector(`label[for="${CSS.escape(this.#seen.id)}"]`)?.textContent || '';
    const key = (name) => h('button', { class: 'btn icon-only', type: 'button' }, icon(this, name));
    const prev = key('left'), next = key('right');
    const title = h('button', { class: 'btn ghost bd-title', type: 'button' }, h('span'), icon(this, 'down'));
    const now = h('p', { class: 'sr-only', 'aria-live': 'polite' });
    const days = h('div', { class: 'bd-days' }), more = h('div', { class: 'bd-more', role: 'group', hidden: true }), body = h('div', { class: 'bd-body' }, days, more);
    const clear = h('button', { class: 'btn ghost', type: 'button', text: word(this, 'clear') });
    clear.addEventListener('click', () => { this.#store(this.#native.map(() => '')); this.#close(true); });
    const texts = this.#typeRow(), note = h('p', { class: 'bd-say field-error', id: nextId('bd-e'), role: 'alert' });
    const row = h('div', { class: 'bd-type', hidden: !inside }, ...texts);
    const pop = h('div', { class: 'dd-list bd-pop', role: 'dialog', 'aria-label': label },
      phone ? h('div', { class: 'dd-title', text: label }) : null, row,
      h('div', { class: 'bd-head' }, prev, title, next), now, body, h('div', { class: 'bd-foot' }, clear, note));
    return { pop, prev, title, next, now, body, days, more, row, texts, note };
  }

  // the calendar that stands open in its card: the server wrote it (CalendarPick); it has no texts and no foot
  #written() {
    const pop = this.querySelector(':scope > .bd-inline');
    if (!pop) return null;
    const [prev, title, next] = pop.querySelectorAll('.bd-head > button');
    const [now, body, days, more] = ['.sr-only', '.bd-body', '.bd-days', '.bd-more'].map((part) => pop.querySelector(part));
    return { pop, prev, title, next, now, body, days, more, row: null, texts: [], note: null };
  }

  #show(inline = false) {
    if (this.#ui || this.#seen?.disabled) return;
    const phone = !inline && !isWide(), inside = !inline && (!!this.#chip || touchPhone());
    if (this.#texts.includes(document.activeElement) && !inside) this.#commit(this.#typed());
    const start = this.#within(parse(this.#native[0].value) || (this.#range ? parse(this.#native[1].value) : null) || this.#today);
    this.#anchor = null; this.#hover = null; this.#mode = 'days';
    this.#view = new Date(Date.UTC(start.getUTCFullYear(), start.getUTCMonth(), 1));
    this.#focus = start;
    const parts = inline ? this.#written() : this.#draw(phone, inside);
    if (!parts) return;
    const { pop, prev, title, next, now, body, days, more, row, texts, note } = parts;
    const scrim = phone ? h('div', { class: 'dd-scrim' }) : null;
    prev.addEventListener('click', () => this.#turn(-1));
    next.addEventListener('click', () => this.#turn(1));
    title.addEventListener('click', () => { if (this.#mode !== 'years') this.#open(this.#mode === 'days' ? 'months' : 'years'); });
    more.addEventListener('click', (e) => { const part = e.target.closest('.bd-part'); if (part) this.#choosePart(part.dataset.part); });
    days.addEventListener('click', (e) => {
      const day = e.target.closest('.mg-day');
      if (!day) return;
      const date = parse(day.dataset.iso);
      // one press chooses: in a card the day is sent at once (also the day that is chosen already)
      if (inline) { this.#store([toIso(date)]); this.#render(); if (this.hasAttribute('data-at-once')) this.#native[0].form?.requestSubmit(); }
      else if (!this.#range) { this.#store([toIso(date)]); this.#close(true); }
      else if (!this.#anchor) { this.#anchor = date; this.#hover = null; { texts[0].value = this.#full(date); texts[1].value = ''; } this.#moveFocus(date); }                // the first press is the start
      else { const pair = [toIso(this.#anchor), toIso(date)].sort(); this.#store(pair); this.#close(true); }                      // the second is the end (an end before the start swaps)
    });
    if (this.#range) {                                                 // the band follows the pointer and the focus while the end is awaited
      const follow = (e) => { const day = e.target.closest?.('.mg-day'); if (day && this.#anchor && this.#ui) { this.#hover = parse(day.dataset.iso); this.#band(); } };
      days.addEventListener('pointerover', follow); days.addEventListener('focusin', follow);
    }
    pop.addEventListener('keydown', (e) => this.#onKey(e));
    this.#swipe(body);
    if (inline) {
      this.#ui = { pop, inline: true, title, prev, next, now, body, days, more, row, texts, typed: false, mark: null, say: () => {}, off: () => {} };
      // a form the browser restored can name another day than the one the server wrote
      if (this.#native[0].value !== this.#native[0].defaultValue) this.#render();
      return;
    }
    // the ground behind the sheet takes the whole press, so the click does not fall on what lies under it (as in Dropdown.js)
    const outside = (e) => { if (e.target !== scrim && !pop.contains(e.target) && !this.contains(e.target)) { this.#close(false, true); onlyCloses(e, this.closest('.fb-form, .fb-stack')); } };
    scrim?.addEventListener('click', () => this.#close(false, true));
    const reposition = (e) => { if (!e || !pop.contains(e.target)) this.#place(); };
    document.addEventListener('pointerdown', outside, true);
    addEventListener('resize', reposition); addEventListener('scroll', reposition, true);
    const off = () => { document.removeEventListener('pointerdown', outside, true); removeEventListener('resize', reposition); removeEventListener('scroll', reposition, true); };
    const say = (text, at) => {
      note.textContent = text;
      texts.forEach((t, i) => { if (i === at) { t.setAttribute('aria-invalid', 'true'); t.setAttribute('aria-describedby', note.id); t.focus(); } else t.removeAttribute('aria-invalid'); });
    };
    this.#ui = { pop, scrim, title, prev, next, now, body, days, more, row, texts, typed: false, mark: null, say, off, step: null };
    // in the top layer (a popover), inside the dialog when the field stands in one, as the dropdown's list: a modal dialog makes everything outside it inert and covers it
    for (const el of [scrim, pop]) if (el && el.showPopover) el.setAttribute('popover', 'manual');
    (this.closest('dialog') || document.body).append(...(scrim ? [scrim] : []), pop);
    for (const el of [scrim, pop]) if (el && el.showPopover) el.showPopover();
    this.classList.add('open');
    (this.#chip ?? this.#key).setAttribute('aria-expanded', 'true');
    // on a phone inside a window or a sheet, Back closes the calendar first (Step.js)
    if (phone && this.closest('dialog, b-sheet') && !this.closest('.fb-form, .fb-stack')) this.#ui.step = opened({ el: pop, close: () => this.#close(false, true) });
    this.#render();
    this.#place();
    if (!row.hidden && this.#bad) say(this.#bad.say, this.#bad.at);
    // at a keyboard the text inside the calendar has the focus (type, or arrow down into the days); a finger gets the days and no keyboard over them
    else if (!row.hidden && !matchMedia('(pointer: coarse)').matches) texts[0].focus();
    else this.#enter();
  }
}

customElements.define('b-date', BDate);
