// Opens the list of a <b-menu> (a <details> with a .menu) at a point of the window, kept inside it: the one place that does it, for the context menu of the desktop (ContextMenu.js) and of a table's row (Table.js).
// The place is set through the style object (the policy allows that); the list takes the keyboard's focus so Escape closes it (Menu.js).
const MARGIN = 8;

// alignRight: x is the right edge of the list (the "⋯" of a row opens it under the button, ending at the button's right edge)
export function openMenuAt(details, x, y, alignRight = false) {
  if (!details) return;
  for (const other of document.querySelectorAll('b-menu > details[open]')) if (other !== details) other.open = false;
  const panel = details.querySelector('.menu');
  panel.classList.add('at-pointer');
  details.open = true;
  const w = panel.offsetWidth;
  const h = panel.offsetHeight;
  // a fixed list is placed from the window, unless an ancestor is its containing block (a table's card holds layout for its container queries): where it stands at 0,0 tells
  panel.style.left = panel.style.top = '0px';
  const at = panel.getBoundingClientRect();
  const left = alignRight ? x - w : x;
  panel.style.left = Math.max(MARGIN, Math.min(left, innerWidth - w - MARGIN)) - at.left + 'px';
  panel.style.top = Math.max(MARGIN, Math.min(y, innerHeight - h - MARGIN)) - at.top + 'px';
  panel.querySelector('.menu-item')?.focus({ preventScroll: true });
  details.addEventListener('toggle', () => { if (!details.open) { panel.classList.remove('at-pointer'); panel.style.left = panel.style.top = ''; } }, { once: true });
}
