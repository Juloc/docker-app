// What a person types into a date field, read without the browser (DatePicker.js; tested with node). Everything is an ISO text yyyy-mm-dd, so nothing depends on a time zone.
// Read: 24.12.2026, 24.12.26, 24.12. and 24.12 (this year), with a comma or a space for the dot (the decimal keypad of an iPhone has a comma), 24122026, 241226, 2026-12-24, 24 Dec 2026, 24. Dezember (with a weekday before it, too).
// Two digits of a year: the last such year that is at most 20 years ahead; the years of min and max move it by a century when only that fits (a birthday "24.12.40" in a field that ends today is 1940).
// Nothing is guessed: a text that is none of these is "wrong", a day that does not exist "none" (29.2. of a common year, 31.4.), a day outside the field's limits "early" or "late".

const AHEAD = 20;
const pad = (n, w = 2) => String(n).padStart(w, '0');
const lengthOf = (year, month) => (month === 2 ? (year % 4 === 0 && (year % 100 !== 0 || year % 400 === 0) ? 29 : 28) : [4, 6, 9, 11].includes(month) ? 30 : 31);
const iso = (y, m, d) => `${pad(y, 4)}-${pad(m)}-${pad(d)}`;
const exists = (y, m, d) => y >= 1000 && y <= 9999 && m >= 1 && m <= 12 && d >= 1 && d <= lengthOf(y, m);

/** A month's name as it is compared: small letters, no dot, no accent, "ae" like "ä". */
const plain = (text) => text.normalize('NFD').replace(/[̀-ͯ.]/g, '').toLowerCase().replace(/ae/g, 'a');

const ENGLISH = ['january', 'february', 'march', 'april', 'may', 'june', 'july', 'august', 'september', 'october', 'november', 'december'];

/** 1 to 12 for a name or its beginning (three letters or more) in one of the lists of twelve names, else 0. */
function monthOf(word, lists) {
  const w = plain(word);
  if (w.length < 3) return 0;
  const found = new Set();
  for (const names of [ENGLISH, ...lists]) names.forEach((name, i) => { const n = plain(name); if (n.startsWith(w) || (n.length >= 3 && w === n)) found.add(i + 1); });
  return found.size === 1 ? [...found][0] : 0;
}

/** The year two digits mean. The limits count by their year only: 31.12.26 in a field that ends on 25.12.2026 is too late, not 1926. */
function yearOf(two, { today, min, max }) {
  const now = +today.slice(0, 4);
  let year = Math.floor((now + AHEAD) / 100) * 100 + two;
  if (year > now + AHEAD) year -= 100;
  const first = min ? +min.slice(0, 4) : 1000, last = max ? +max.slice(0, 4) : 9999;
  if (year > last && year - 100 >= first) year -= 100;
  else if (year < first && year + 100 <= last) year += 100;
  return year;
}

/**
 * Reads a typed text. Returns { iso } for a day, { iso: '' } for nothing typed, else { error } ('wrong', 'none', 'early', 'late').
 * options: today (ISO), min and max (ISO or empty), months (lists of twelve names of the page's language).
 */
export function readDate(text, options) {
  const t = text.trim().replace(/\s+/g, ' ');
  if (!t) return { iso: '' };
  let m, day, month, year = '';
  if ((m = /^(\d{4})-(\d{1,2})-(\d{1,2})$/.exec(t))) [, year, month, day] = m;
  else if ((m = /^(\d{2})(\d{2})(\d{4}|\d{2})$/.exec(t))) [, day, month, year] = m;
  else if ((m = /^(\d{1,2})(?:[.,] ?| )(\d{1,2})(?:(?:[.,] ?| )(\d{4}|\d{2})?)?$/.exec(t))) [, day, month, year = ''] = m;
  else if ((m = /^(?:\p{L}+\.?,? )?(\d{1,2})\.? ?(\p{L}+)\.?,? ?(\d{4}|\d{2})?$/u.exec(t))) {
    [, day, month, year = ''] = m;
    month = monthOf(month, options.months ?? []);
    if (!month) return { error: 'wrong' };
  } else return { error: 'wrong' };
  day = +day; month = +month;
  if (month < 1 || month > 12 || day < 1 || day > 31) return { error: 'none' };
  const y = year.length === 4 ? +year : year.length === 2 ? yearOf(+year, options) : +options.today.slice(0, 4);
  if (!exists(y, month, day)) return { error: 'none' };
  const value = iso(y, month, day);
  if (options.min && value < options.min) return { error: 'early' };
  if (options.max && value > options.max) return { error: 'late' };
  return { iso: value };
}

export const YEARS = 24;           // the years of one page of the calendar: six rows of four, as high as six weeks

/** The first year of the page a year stands on. */
export const yearPage = (year) => Math.floor(year / YEARS) * YEARS;

/** Whether a month (yyyy-mm) or a year (yyyy) lies wholly outside the limits. */
export const outside = (part, min, max) => !!((min && part < min.slice(0, part.length)) || (max && part > max.slice(0, part.length)));

/** The six weeks a month is always drawn with: 42 ISO days from the Monday on or before its first. */
export function sixWeeks(year, month, weekStart = 1) {
  const first = new Date(Date.UTC(year, month - 1, 1)), lead = (first.getUTCDay() - weekStart + 7) % 7;
  return Array.from({ length: 42 }, (_, i) => { const d = new Date(first.getTime() + (i - lead) * 86400000); return iso(d.getUTCFullYear(), d.getUTCMonth() + 1, d.getUTCDate()); });
}
