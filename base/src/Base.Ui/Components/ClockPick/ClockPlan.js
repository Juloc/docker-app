// What <b-clockpick> decides without touching the page (pure; run in node by ClockPickTests). The face is a square of SIZE units, its middle at SIZE/2: hours in two rings
// (1 to 12 outside, 13 to 23 and 00 inside), minutes on the outer ring. An angle is clockwise from twelve o'clock.
export const SIZE = 256, MIDDLE = SIZE / 2, OUTER = 104, INNER = 68, PLATE = 19;

const pad = (n) => String(n).padStart(2, '0');
export const format = (hour, minute) => `${pad(hour)}:${pad(minute)}`;

/** {hour, minute} of "HH:mm" (seconds allowed and dropped), else null. */
export function parse(value) {
  const m = /^(\d{2}):(\d{2})(?::\d{2}(?:\.\d+)?)?$/.exec(value ?? '');
  return m && +m[1] < 24 && +m[2] < 60 ? { hour: +m[1], minute: +m[2] } : null;
}

/** Where a time without a value starts: the next full hour. */
export const startOf = (now) => ({ hour: (now.getHours() + 1) % 24, minute: 0 });

const angleOf = (dx, dy) => (Math.atan2(dx, -dy) * 180 / Math.PI + 360) % 360;

/** The hour at a point, from the middle of the face: the ring is the nearer one. */
export function hourAt(dx, dy) {
  const step = Math.round(angleOf(dx, dy) / 30) % 12;
  if (Math.hypot(dx, dy) < (OUTER + INNER) / 2) return step === 0 ? 0 : step + 12;
  return step === 0 ? 12 : step;
}

export const minuteAt = (dx, dy) => Math.round(angleOf(dx, dy) / 6) % 60;

const at = (angle, radius) => ({
  x: Math.round((MIDDLE + radius * Math.sin(angle * Math.PI / 180)) * 100) / 100,
  y: Math.round((MIDDLE - radius * Math.cos(angle * Math.PI / 180)) * 100) / 100,
});
export const hourPlace = (hour) => at((hour % 12) * 30, hour === 0 || hour > 12 ? INNER : OUTER);
export const minutePlace = (minute) => at(minute * 6, OUTER);

/** One step up or down, round the clock. */
export const step = (value, by, size) => (((value + by) % size) + size) % size;

/**
 * The digits typed into the hour (max 23) or the minute (max 59): {value, done}. Done once no further digit can follow (two digits, or a first one that is too big to
 * start a two-digit value). A digit that would make the number too big starts again.
 */
export function typed(buffer, digit, max) {
  let text = buffer + digit;
  if (+text > max) text = digit;
  const value = +text;
  return { text, value, done: text.length >= 2 || value * 10 > max };
}
