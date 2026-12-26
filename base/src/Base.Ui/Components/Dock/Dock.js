import { onPage } from './dom.js';

/* A page in a frame of the phone shell (decision 851: the frame is named 'b-phone-shell', PhoneBack.js) says so on <html>, so the stylesheet leaves out this bar of places (the shell's three buttons are the navigation); a computer's window never has the name. */
if (window.parent !== window && window.name === 'b-phone-shell') document.documentElement.classList.add('in-phone-shell');

onPage(() => {
/* The chosen place is in sight when the page opens (decision 806: the row's own scrollLeft, the page stays). The stylesheet sizes the places; nothing is measured into them. */
const row = document.querySelector('.shell-tabs .tabs-scroll'), cur = row?.querySelector('[aria-current="page"]');
const center = () => { if (cur && getComputedStyle(row).direction === 'ltr') row.scrollLeft = cur.offsetLeft - (row.clientWidth - cur.offsetWidth) / 2; };
center();
document.fonts.ready.then(center);      // the web font moves the names
});
