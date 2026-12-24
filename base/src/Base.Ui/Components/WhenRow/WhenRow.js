// <b-when> (WhenRow, decision 958): day, from and to in one line. A typed time is written as HH:MM ("1830", "18:30", "18.30", "18"). When the start or the day changes, the end moves along and keeps the length;
// a change of the end by the person sets the new length; past midnight the last day follows (and "several days" switches itself on, off again when the times are on one day). Without this script the fields are
// plain ones and the server says what is wrong (WhenRow.TryRead). The words stay the server's; nothing is kept in the browser beyond the fields.
const DAY = 1440;

/** The minutes after midnight of a typed time, or null. */
export function minutesOf(text) {
  const t = String(text ?? '').trim().replace('.', ':');
  const m = /^(\d{1,2}):(\d{2})$/.exec(t) || /^(\d{1,2})(\d{2})$/.exec(t) || /^(\d{1,2})$/.exec(t);
  if (!m) return null;
  const hours = Number(m[1]), minutes = Number(m[2] ?? 0);
  return hours < 24 && minutes < 60 ? hours * 60 + minutes : null;
}

export const clockOf = (minutes) => `${String(Math.floor(minutes / 60)).padStart(2, '0')}:${String(minutes % 60).padStart(2, '0')}`;

/** The day number of an ISO date, or null. */
export function dayOf(iso) {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso || '');
  return m ? Date.UTC(+m[1], +m[2] - 1, +m[3]) / 86400000 : null;
}

export const isoOf = (day) => new Date(day * 86400000).toISOString().slice(0, 10);

/** How long the entry is: minutes between the times and whole days between the first and the last day; a part that cannot be read keeps what was known before. */
export function lengthOf(s, known = { minutes: null, days: 0 }) {
  if (s.day === null || s.last === null) return known;
  const days = s.last - s.day;
  if (days < 0) return known;
  if (s.from === null || s.to === null) return { minutes: known.minutes, days };
  const minutes = days * DAY + s.to - s.from;
  return minutes < 0 ? { minutes: known.minutes, days } : { minutes, days };
}

/**
 * What follows from a change of one field: `s` holds the fields as they are now ({day, last, from, to, many}), `was` as they were before, `what` names the field changed
 * ('day', 'from', 'to', 'last', 'many'), `length` what `lengthOf` knew. Returns the new {last, to, many}; fields that do not follow come back unchanged.
 */
export function follow(s, was, what, length, allDay = false) {
  let { last, to, many } = s;
  const spanned = was.day !== null && was.last !== null ? was.last - was.day : 0;
  if (what === 'many') last = many ? last : s.day;
  else if (what === 'day' && s.day !== null && !(s.many && was.last === null)) last = s.day + length.days;          // a last day not chosen yet stays for the server
  else if (what === 'from' && !allDay && s.day !== null && s.from !== null && length.minutes !== null) {
    const end = s.day * DAY + s.from + length.minutes;
    last = Math.floor(end / DAY);
    to = end - last * DAY;
  } else if (what === 'to' && !allDay && s.day !== null && s.from !== null && s.to !== null) {
    // one day, or the one night the times themselves ask for: the last day follows the times; an entry of several days keeps its days
    const night = spanned === 1 && was.to !== null && was.from !== null && was.to <= was.from;
    if (spanned === 0 || night) last = s.day + (s.to < s.from ? 1 : 0);
  }
  if (what !== 'many' && last !== null && s.day !== null) many = last > s.day ? true : spanned > 0 && what !== 'last' ? false : s.many;
  return { last, to, many };
}

if (typeof customElements !== 'undefined') {
  customElements.define('b-when', class extends HTMLElement {
    #f = null;
    #was = null;
    #length = { minutes: null, days: 0 };
    #busy = false;
    #stop = null;

    connectedCallback() {
      const field = (key) => this.querySelector(`input[data-when="${key}"]`);
      this.#f = { day: field('day'), from: field('from'), to: field('to'), last: field('last'), many: field('many'), all: field('all') };
      if (!this.#f.day || !this.#f.from || !this.#f.to) return;
      this.#was = this.#read();
      this.#length = lengthOf(this.#was);
      this.#stop = new AbortController();
      this.addEventListener('change', (e) => this.#changed(e.target), { signal: this.#stop.signal });
    }

    disconnectedCallback() { this.#stop?.abort(); }

    #read() {
      const f = this.#f, day = dayOf(f.day.value), many = !!f.many?.checked;
      return { day, last: many && f.last ? dayOf(f.last.value) : day, from: minutesOf(f.from.value), to: minutesOf(f.to.value), many };
    }

    #changed(target) {
      if (this.#busy) return;
      const f = this.#f, what = target.dataset.when;
      if (!what) return;
      if (what === 'from' || what === 'to') {
        const typed = minutesOf(target.value);
        if (typed !== null) target.value = clockOf(typed);
      }
      if (what !== 'all') {
        const now = this.#read();
        const next = follow(now, this.#was, what, this.#length, !!f.all?.checked);
        this.#busy = true;
        if (next.to !== now.to && next.to !== null) f.to.value = clockOf(next.to);
        if (f.many) f.many.checked = next.many;
        if (f.last && next.last !== null && f.last.value !== isoOf(next.last)) {
          f.last.value = isoOf(next.last);
          f.last.dispatchEvent(new Event('change', { bubbles: true }));        // the date picker paints its button anew
        }
        this.#busy = false;
      }
      this.#was = this.#read();
      this.#length = lengthOf(this.#was, this.#length);
    }
  });
}
