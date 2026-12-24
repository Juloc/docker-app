// what a script does to the bar of a Meter (Meter.cs): set its share in either form (decision 953). A share is a class of whole percent (form A) or how many of the twenty segments are filled (form B), never a style (SEC-02).
export function setShare(row, percent) {
  const fill = row.querySelector('.mfill');
  if (fill) { fill.className = 'mfill'; fill.classList.add('meter-w-' + percent); return; }
  const filled = percent <= 0 ? 0 : percent >= 100 ? 20 : Math.min(19, Math.max(1, Math.round(percent / 5)));
  row.querySelectorAll('.mseg').forEach((s, i) => s.classList.toggle('f', i < filled));
}
