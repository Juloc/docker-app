// The chosen names of a filter in a field of fixed width, the same rule as FitNames.cs: as many as fit with commas, the rest as "+3". Counted in characters and never measured.
const rest = (n) => (n > 0 ? ', +' + n : '');

export function fitNames(names, fit) {
  for (let k = names.length; k > 0; k--) {
    const head = names.slice(0, k).join(', '), tail = rest(names.length - k);
    if (head.length + tail.length <= fit) return [head, tail];
  }
  if (!names.length) return ['', ''];
  const tail = rest(names.length - 1);
  let cut = Math.min(names[0].length, Math.max(1, fit - tail.length - 1));
  if (cut > 1 && /[\uD800-\uDBFF]/.test(names[0][cut - 1])) cut--;
  return [names[0].slice(0, cut).replace(/ +$/, '') + '\u2026', tail];
}
