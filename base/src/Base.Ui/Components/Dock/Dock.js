import { onPage } from './dom.js';

/* A page in a frame of the phone shell (decision 851: the frame is named 'b-phone-shell', PhoneBack.js) says so on <html>, so the stylesheet leaves out this bar of places (the shell's three buttons are the navigation); a computer's window never has the name. */
if (window.parent !== window && window.name === 'b-phone-shell') document.documentElement.classList.add('in-phone-shell');

onPage(() => {
/* Decision 806: the current place is centred in the swiping row (its own scrollLeft; the page stays). */
const row = document.querySelector('.shell-tabs .tabs-scroll'), cur = row?.querySelector('[aria-current="page"]');
const center = () => { if (cur && getComputedStyle(row).direction === 'ltr') row.scrollLeft = cur.offsetLeft - (row.clientWidth - cur.offsetWidth) / 2; };
center();

/* Look 3D (decision 861): the slots share the whole row (CSS: flex 1 from 0, so no empty ends); a slot is never narrower than its name needs, the name plus 28 px, so the key (the slot minus 8 px) keeps 10 px at each side of the name
   and a name is always narrower than its key; at least 46 px. A long name takes what it needs and the others give it (the row's own flex). Up to five places all stand in the row with their whole names: the 28 px get smaller
   until they fit (decision 976); only with more places, or names that are wider than the row by themselves, it swipes. After the fonts are there, and when the row changes its width. */
if (row) document.fonts.ready.then(() => {
  const fit = () => {
    const slots = [...row.children];
    const widths = slotWidths(slots.map((a) => a.querySelector(':scope > span:last-child')?.scrollWidth ?? 0), row.clientWidth);
    slots.forEach((a, i) => { a.style.minWidth = `${widths[i]}px`; });
    center();
  };
  fit();
  if ('ResizeObserver' in window) new ResizeObserver(fit).observe(row);      // a turned phone, or a window made narrow: the hidden row had no width
});
});

/** The least width of each slot for names of these widths in a row of <room> px (0: the row is not shown). */
export function slotWidths(names, room) {
  const at = (pad) => names.map((n) => Math.max(46, Math.ceil(n + pad)));
  const sum = (w) => w.reduce((a, b) => a + b, 0);
  let pad = 28;
  if (room > 0 && names.length <= 5) while (pad > 1 && sum(at(pad)) > room) pad--;
  return at(pad);
}
