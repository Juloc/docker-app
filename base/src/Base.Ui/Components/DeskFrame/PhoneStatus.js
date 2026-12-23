// What the right end of the phone's status bar shows (decision 852), as one pure function so it is tested alone (tests/Base.Tests/js/phone-status.test.mjs); Phone.js asks it and sets the marks.
// Nothing is made up: a value the device does not give (no Battery API, no connection state) is null and its mark stays hidden.
//   level     the charge as a fraction 0..1 (navigator.getBattery().level), or null/undefined/NaN when the browser has no battery
//   charging  the battery is charging
//   online    navigator.onLine, or null/undefined when unknown
// Answers { battery: { percent, low, charging } | null, link: 'on' | 'off' | null }.
export const LOW = 15;

export function statusMarks({ level = null, charging = false, online = null } = {}) {
  const known = typeof level === 'number' && Number.isFinite(level);
  const percent = known ? Math.min(100, Math.max(0, Math.round(level * 100))) : null;
  return {
    battery: percent === null ? null : { percent, low: percent <= LOW && !charging, charging: !!charging },
    link: online === true ? 'on' : online === false ? 'off' : null,
  };
}
