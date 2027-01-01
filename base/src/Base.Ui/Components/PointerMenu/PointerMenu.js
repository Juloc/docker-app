// PointerMenu (decision 1179): the ONE right click, long press (touch) and menu key. Whatever has a "⋯" list or named actions opens that same list at the pointer: a table row, an app tile, a dock item, a window's title bar, a calendar
// (all <b-context>), a row of a SplitList with actions, a row with a "⋯", a card with a "⋯" in its head; on one of several chosen rows it is the menu of the chosen (selection-menu.js). The browser keeps its own menu in fields, on
// marked words and on a link held with Shift. Loaded by what has such a list (Menu, ContextMenu, Table.js, SplitList); no app writes anything.
import { openMenuAt } from './menu-at.js';
import { browsersOwn, bulkButtons, openSelectionMenu } from './selection-menu.js';

const LONG_PRESS = 500, SLOP = 8;
const HOST = 'b-context, [data-no-context], tr.t-row, .split-list > li, li:has(.row-more > b-menu), li.row, .card:has(> .card-head > b-menu)';
const CHOSEN = 'input.t-check, input.rg-tick';

/** Opens a row's own list at a point; a form in it that asks for the page it stands on ({here}) gets that address first. */
export function openRowMenu(details, x, y, alignRight = false) {
  const here = location.pathname + location.search;
  for (const input of details.querySelectorAll('input[name="next"]')) if (input.value === '{here}' || input.dataset.here) { input.dataset.here = '1'; input.value = here; }
  openMenuAt(details, x, y, alignRight);
}

/** The innermost thing with a menu around the target; null on a list that is open, or where a part says no (data-no-context). */
function hostOf(target) {
  if (!(target instanceof Element)) return null;
  const host = target.closest(HOST);
  if (!host || host.hasAttribute('data-no-context')) return null;
  const list = target.closest('.menu');
  return list && host.contains(list) ? null : host;
}

function chosenOf(host) {
  const box = host.querySelector(CHOSEN);
  if (!box?.checked) return null;
  const form = box.getAttribute('form');
  const boxes = [...document.querySelectorAll(CHOSEN)].filter((b) => b.checked && b.getAttribute('form') === form);
  return boxes.length > 1 ? bulkButtons(form, host.closest('b-table')) : null;
}

// the host's own "⋯" list, and how to open it at a point; null: it has none, or none that can be seen here
function menuOf(host) {
  const chosen = host.matches('b-context') ? null : chosenOf(host);
  if (chosen?.length) return (x, y) => openSelectionMenu(chosen, x, y);
  const keys = host.querySelectorAll(':scope > .split-acts > button, :scope > b-swap > .split-acts > button');
  if (keys.length) return (x, y) => openSelectionMenu([...keys], x, y);
  const own = host.matches('b-context') ? host.querySelector(':scope > b-menu > details')
    : host.matches('tr') ? host.querySelector('td.c-act b-menu > details')
    : host.matches('.card') ? host.querySelector(':scope > .card-head > b-menu > details')
    : [...host.querySelectorAll('b-menu > details')].find((d) => d.closest(HOST) === host && d.checkVisibility());
  return own ? (x, y) => openRowMenu(own, x, y) : null;
}

// where a key's menu stands: at the thing itself
function place(host, target) {
  const r = (host.matches('b-context') ? target : host).getBoundingClientRect();
  return [host.matches('b-context') ? r.left : r.left + 24, r.bottom];
}

let timer = 0, from = null, swallow = false;
const cancel = () => { clearTimeout(timer); timer = 0; from = null; };

// A long press belongs to someone else where it starts choosing: a table that can choose rows (data-hold), a list with swipe and selection (data-gestures)
const claimed = (host) => (host.matches('tr') && !!host.closest('b-table[data-hold]') && !!host.querySelector('input.t-check')) || !!host.closest('[data-gestures]');

function listen() {
  addEventListener('contextmenu', (e) => {
    if (e.defaultPrevented || browsersOwn(e)) return;
    if (e.shiftKey && (e.clientX || e.clientY) && e.target.closest?.('a[href]')) return;          // Shift and a right click on a link: the browser's
    const host = hostOf(e.target), open = host && menuOf(host);
    if (!open) return;
    cancel();
    e.preventDefault();
    if (e.clientX === 0 && e.clientY === 0) open(...place(host, e.target)); else open(e.clientX, e.clientY);          // a key makes the browser's event with no place
  });

  addEventListener('keydown', (e) => {
    if (e.defaultPrevented || !(e.key === 'ContextMenu' || (e.shiftKey && e.key === 'F10')) || browsersOwn(e)) return;
    const host = hostOf(e.target), open = host && menuOf(host);
    if (!open) return;
    e.preventDefault();
    open(...place(host, e.target));
  });

  addEventListener('pointerdown', (e) => {
    if (e.pointerType === 'mouse') return;
    const host = hostOf(e.target);
    if (!host || claimed(host) || (host.matches('tr') && e.target.closest('input, button'))) return;
    cancel();
    from = [e.clientX, e.clientY];
    timer = setTimeout(() => {
      const [x, y] = from, open = menuOf(host);
      cancel();
      if (!open) return;
      swallow = true;          // the release after the long press must not follow the link under the finger
      setTimeout(() => { swallow = false; }, 800);
      open(x, y);
    }, LONG_PRESS);
  });
  addEventListener('pointermove', (e) => { if (from && Math.hypot(e.clientX - from[0], e.clientY - from[1]) > SLOP) cancel(); });
  for (const name of ['pointerup', 'pointercancel', 'scroll']) addEventListener(name, cancel, true);
  // the release must not make the mouse events a tap makes: they would move the focus to the entry under the finger, and the menu that lost it would close
  addEventListener('touchend', (e) => { if (swallow && e.cancelable) e.preventDefault(); }, { capture: true, passive: false });
  addEventListener('click', (e) => {
    if (!swallow) return;
    swallow = false;
    if (e.target.closest?.('.menu')) return;
    e.preventDefault();
    e.stopPropagation();
  }, true);
}

// once per page, also when the file is loaded under two addresses (its part names it, Menu.js and Table.js import it)
if (!window.basePointerMenu) { window.basePointerMenu = true; listen(); }
