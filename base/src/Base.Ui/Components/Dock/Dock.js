import { onPage } from './dom.js';

onPage(() => {
/* The chosen place is in sight when the page opens (decision 806: the row's own scrollLeft, the page stays). The stylesheet sizes the places; nothing is measured into them. */
const row = document.querySelector('.shell-tabs .tabs-scroll'), cur = row?.querySelector('[aria-current="page"]');
const center = () => { if (cur && getComputedStyle(row).direction === 'ltr') row.scrollLeft = cur.offsetLeft - (row.clientWidth - cur.offsetWidth) / 2; };
center();
document.fonts.ready.then(center);      // the web font moves the names
});
