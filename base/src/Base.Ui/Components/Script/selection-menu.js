// The menu of several chosen entries (a right click on a chosen row or tile): its lines are the page's bulk buttons (the same form, name and value), so the same post runs. Used by PointerMenu.js (also for the named actions of one row).
import { h } from './dom.js';
import { openMenuAt } from './menu-at.js';

/** The bulk buttons of a selection's form: the page's pill (ActionBar.SelectionForm), else the ones inside `own`, once each. */
export function bulkButtons(form, own) {
  const seen = new Set(), out = [];
  const all = form ? [...document.querySelectorAll('button[form][name]')].filter((b) => b.getAttribute('form') === form && !b.closest('b-table tbody, .menu, .selection-bar')) : [];
  for (const b of all.length ? all : [...(own?.querySelectorAll('.bulk-actions button[name]') ?? [])]) {
    const k = b.name + '=' + b.value;
    if (!seen.has(k)) { seen.add(k); out.push(b); }
  }
  return out;
}

/** Puts a menu into the page and opens it at a point; it goes away when it closes. */
export function openFloating(box, x, y) {
  document.body.append(box);
  const details = box.querySelector('details');
  details.addEventListener('toggle', () => { if (!details.open) setTimeout(() => box.remove()); });
  openMenuAt(details, x, y);
}

/** The menu made of those buttons at a point. */
export function openSelectionMenu(buttons, x, y) {
  const items = buttons.map((b) => {
    const item = h('button', { class: 'menu-item' + (b.classList.contains('dgo') || b.classList.contains('danger') ? ' danger' : ''), type: 'submit', role: 'menuitem', name: b.name, value: b.value });
    const form = b.getAttribute('form'); if (form) item.setAttribute('form', form);
    const ic = b.querySelector('.icon'); if (ic) item.append(ic.cloneNode(true));
    item.append(h('span', { class: 'grow' }, b.textContent.trim() || b.title || b.getAttribute('aria-label') || ''));          // a key of the pill may show its sign alone
    return item;
  });
  const box = h('b-menu', { class: 't-bulk-menu' }, h('details', { class: 'menu-wrap' }, h('summary', { hidden: '' }), h('div', { class: 'menu', role: 'menu' }, ...items)));
  openFloating(box, x, y);
}

/** Whether the browser's own menu belongs here: in a field to type in, and on words the person has marked. */
export function browsersOwn(e) {
  if (e.target.closest?.('input:not([type="checkbox"], [type="radio"], [type="button"], [type="submit"]), textarea, [contenteditable]:not([contenteditable="false"])')) return true;
  const sel = getSelection();
  return !!sel && !sel.isCollapsed && sel.toString().trim() !== '' && sel.containsNode(e.target, true);
}
