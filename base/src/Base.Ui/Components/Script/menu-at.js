// Opens the list of a <b-menu> (a <details> with a .menu) at a point of the window, kept inside it: the one place that does it, for the context menu of the desktop (ContextMenu.js) and of a table's row (Table.js).
// The place is set through the style object (the policy allows that); the list takes the keyboard's focus so Escape closes it (Menu.js).
const MARGIN = 8;

// A row's menu (the "⋯" of a table row, any .t-more or .row-more, a hidden menu in a td.c-act) opens in the TOP LAYER: a card with overflow:hidden cannot cut it (2.0.1). The panel becomes a manual popover while its
// <details> is open (manual: Menu.js already closes it on a press outside and on Escape); without script it stays what it was, an absolute list. Not at a pointer? Then it stands under the "⋯", right edges together.
export const isRowMenu = (d) => d instanceof HTMLDetailsElement && d.classList.contains('menu-wrap') && !!d.closest('.t-more, .row-more, td.c-act');
export function topLayer(details) {
  const panel = details.querySelector(':scope > .menu');
  if (!panel || !isRowMenu(details) || !details.open || typeof panel.showPopover !== 'function') return;
  if (!panel.matches(':popover-open')) {
    panel.setAttribute('popover', 'manual');
    panel.showPopover();
    const back = () => {      // the toggle of the opening comes too (it is queued): only the closing ends it
      if (details.open) return;
      details.removeEventListener('toggle', back);
      try { panel.hidePopover(); } catch { /* it was closed already */ }
      panel.removeAttribute('popover');
    };
    details.addEventListener('toggle', back);
  }
  if (panel.classList.contains('at-pointer') || matchMedia('(max-width: 599px)').matches) return;     // the pointer's place is set by openMenuAt; a phone shows the sheet (the stylesheet)
  const b = (details.querySelector(':scope > summary') || details).getBoundingClientRect();
  const w = panel.offsetWidth, h = panel.offsetHeight;
  const top = b.bottom + 6 + h > innerHeight - MARGIN && b.top - 6 - h >= MARGIN ? b.top - 6 - h : b.bottom + 6;
  panel.style.right = panel.style.bottom = 'auto';
  panel.style.left = Math.max(MARGIN, Math.min(b.right - w, innerWidth - w - MARGIN)) + 'px';
  panel.style.top = Math.max(MARGIN, top) + 'px';
}

// alignRight: x is the right edge of the list (the "⋯" of a row opens it under the button, ending at the button's right edge)
export function openMenuAt(details, x, y, alignRight = false) {
  if (!details) return;
  for (const other of document.querySelectorAll('b-menu > details[open]')) if (other !== details) other.open = false;
  const panel = details.querySelector('.menu');
  panel.classList.add('at-pointer');
  details.open = true;
  topLayer(details);
  const w = panel.offsetWidth;
  const h = panel.offsetHeight;
  // a fixed list is placed from the window, unless an ancestor is its containing block (a table's card holds layout for its container queries): where it stands at 0,0 tells
  panel.style.left = panel.style.top = '0px';
  const at = panel.getBoundingClientRect();
  const left = alignRight ? x - w : x;
  panel.style.left = Math.max(MARGIN, Math.min(left, innerWidth - w - MARGIN)) - at.left + 'px';
  panel.style.top = Math.max(MARGIN, Math.min(y, innerHeight - h - MARGIN)) - at.top + 'px';
  panel.querySelector('.menu-item')?.focus({ preventScroll: true });
  details.addEventListener('toggle', () => { if (!details.open) { panel.classList.remove('at-pointer'); panel.style.left = panel.style.top = panel.style.right = panel.style.bottom = ''; } }, { once: true });
}
