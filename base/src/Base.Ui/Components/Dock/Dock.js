import { onPage } from './dom.js';

/* A page in a frame of the phone shell (decision 851: the frame is named 'b-phone-shell', PhoneBack.js) says so on <html>, so the stylesheet leaves out this bar of places (the shell's three buttons are the navigation); a computer's window never has the name. */
if (window.parent !== window && window.name === 'b-phone-shell') document.documentElement.classList.add('in-phone-shell');

onPage(() => {
/* Decision 806: the current place is centred in the swiping row (its own scrollLeft; the page stays). */
const row = document.querySelector('.shell-tabs .tabs-scroll'), cur = row?.querySelector('[aria-current="page"]');
const center = () => { if (cur && getComputedStyle(row).direction === 'ltr') row.scrollLeft = cur.offsetLeft - (row.clientWidth - cur.offsetWidth) / 2; };
center();

/* Look 3D (decision 861): the slots share the whole row (CSS: flex 1 from 0, so no empty ends); a slot is never narrower than its name needs, the name plus 28 px, so the key (the slot minus 8 px) keeps 10 px at each side of the name
   and a name is always narrower than its key; at least 46 px. A long name takes what it needs and the others give it (the row's own flex); only when the names together need more than the row, it swipes. Once, after the fonts are there. */
if (row) document.fonts.ready.then(() => {
  for (const a of row.children) a.style.minWidth = `${Math.max(46, Math.ceil((a.querySelector(':scope > span:last-child')?.scrollWidth ?? 0) + 28))}px`;
  center();
});
});
