// What <b-whenpick> decides without touching the page. Pure: run in node by WhenPickTests. A field is {value, hand}: hand says the person chose it (or the server wrote it); a suggestion never replaces that.
const FIELDS = ['day', 'time'];

export const initial = (day = '', time = '') => ({ day: { value: day || '', hand: !!day }, time: { value: time || '', hand: !!time } });

/** A choice by hand; an empty value is a choice too. */
export const choose = (state, field, value) => ({ ...state, [field]: { value: value || '', hand: true } });

/** What was read from a sentence: it fills every field the person has not chosen; a field it does not name is emptied. */
export function suggest(state, read) {
  const next = { ...state };
  for (const field of FIELDS) if (!state[field].hand) next[field] = { value: read?.[field] || '', hand: false };
  return next;
}

/** What the two fields show and whether each is posted. A time without a day means today: the day shows today, but it is not posted and a later suggestion may replace it. */
export function view(state, today) {
  const of = (field) => ({ value: state[field].value, posted: state[field].hand || !state[field].value });
  const day = of('day'), time = of('time');
  if (!state.day.hand && !state.day.value && time.value) return { day: { value: today, posted: false }, time };
  return { day, time };
}

/** The day of a quick choice, from today (yyyy-mm-dd): weekend is the next Saturday, on a Saturday the one after. */
export function quickDay(kind, today) {
  const date = new Date(today + 'T00:00:00Z');
  const add = kind === 'tomorrow' ? 1 : kind === 'weekend' ? (6 - date.getUTCDay() + 7) % 7 || 7 : 0;
  date.setUTCDate(date.getUTCDate() + add);
  return date.toISOString().slice(0, 10);
}
