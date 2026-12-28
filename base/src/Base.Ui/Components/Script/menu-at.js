// Opens the list of a <b-menu> (a <details> with a .menu) at a point of the window, kept inside it: the one place that does it, for the context menu of the desktop (ContextMenu.js) and of a table's row (Table.js).
// The place is set through the style object (the policy allows that); the list takes the keyboard's focus so Escape closes it (Menu.js).
const MARGIN = 8;

// Every list that hangs under a key (the "⋯" of a row or a card, a Menu, the period stepper's kind, a split button's alternatives) opens in the TOP LAYER: a card, a row, a cell, a scrolling box or a dialog cannot cut it (2.0.1). The panel becomes
// a manual popover while its <details> is open (manual: Menu.js already closes it on a press outside and on Escape); without script it stays what it was, an absolute list. It stands at its key and follows it when the page or a box scrolls (and
// closes when the key is scrolled away), opens upwards without room below and keeps 8 px to every edge. A menu placed by another script (the desk's and the context menus of a thing, a list opened at the pointer) is left to that script.
export const isRowMenu = (d) => d instanceof HTMLDetailsElement && d.classList.contains('menu-wrap') && !!d.closest('.t-more, .row-more, td.c-act, .callist');
const SHEET = '.t-explorer .t-more, .row-more';      // on a phone these are a sheet from below (the stylesheet)
const STYLES = ['position', 'left', 'top', 'right', 'bottom', 'margin', 'width', 'maxHeight', 'overflowY', 'boxSizing', 'border', 'flexDirection'];
export const panelOf = (d) => d.querySelector(':scope > .menu, :scope > .split-pop');

// The edge below which nothing is seen: the window's, or the top of the phone's navigation where the page has it itself.
export function floorOf() {
  const nav = document.querySelector('.p-nav');
  return nav?.offsetHeight ? nav.getBoundingClientRect().top : document.documentElement.clientHeight;
}

// Is the key still to be seen: inside the window and inside every box round it that cuts or scrolls?
function seen(key) {
  const b = key.getBoundingClientRect(), x = b.left + b.width / 2, y = b.top + b.height / 2;
  if (x < 0 || y < 0 || x > innerWidth || y > innerHeight) return false;
  for (let e = key.parentElement; e && e !== document.body && e !== document.documentElement; e = e.parentElement) {
    if (getComputedStyle(e).overflowY === 'visible') continue;
    const r = e.getBoundingClientRect();
    if (y < r.top || y > r.bottom) return false;
  }
  return true;
}

function place(details, panel) {
  const split = panel.classList.contains('split-pop');
  const anchor = split ? details.closest('.btn-split') : details.querySelector(':scope > summary') || details;
  Object.assign(panel.style, { position: 'fixed', margin: '0', right: 'auto', bottom: 'auto', left: '0px', top: '0px', maxHeight: '', overflowY: '', boxSizing: 'border-box' });
  const b = anchor.getBoundingClientRect(), floor = floorOf(), width = document.documentElement.clientWidth;
  if (split) Object.assign(panel.style, { border: '0', width: Math.min(b.width + 16, width - 2 * MARGIN) + 'px' });      // as wide as the split button and its padding
  const at = spot({ key: b, w: panel.offsetWidth, h: panel.offsetHeight, floor, width, start: details.classList.contains('start'), split, below: split && !!anchor.classList.contains('below') });
  if (at.max !== null) Object.assign(panel.style, { maxHeight: at.max + 'px', overflowY: 'auto' });
  if (split) panel.style.flexDirection = at.up ? 'column-reverse' : 'column';      // the first choice stays the nearest
  panel.style.left = at.left + 'px';
  panel.style.top = at.top + 'px';
}

// Where a list of w x h stands for its key (a rect of the window): under it, the right edges together (a list that starts at its key: the left ones); a split button's alternatives above it unless it says below. The other side when this one has
// no room; neither holding it, the wider one, and the list scrolls there (max). Always 8 px inside the window.
export function spot({ key, w, h, floor, width, start = false, split = false, below = false }) {
  const gap = split ? 0 : 6;
  const under = floor - MARGIN - key.bottom - gap, over = key.top - gap - MARGIN;
  const up = split && !below ? h <= over || over >= under : h > under && (h <= over || over > under);
  const room = up ? over : under;
  const max = h > room ? Math.max(room, 44) : null;
  const left = split ? key.left - 8 : start ? key.left : key.right - w;
  const tall = max ?? h;
  return { up, max, left: Math.max(MARGIN, Math.min(left, width - w - MARGIN)), top: Math.max(MARGIN, up ? key.top - gap - tall : key.bottom + gap) };
}

export function topLayer(details) {
  const panel = panelOf(details);
  if (!panel || !details.open || typeof panel.showPopover !== 'function') return;
  if (!isRowMenu(details) && (details.closest('b-context') || panel.classList.contains('at-pointer'))) return;      // placed by its own script
  const sheet = () => matchMedia('(max-width: 599px)').matches && !!details.closest(SHEET);
  if (!panel.matches(':popover-open')) {
    // a phone's sheet gets its ground in the top layer too, under it (a popover's ::backdrop takes no press)
    let ground = null;
    if (sheet()) {
      ground = document.createElement('div');
      ground.className = 'menu-scrim';
      ground.setAttribute('popover', 'manual');
      panel.before(ground);
      ground.showPopover();
    }
    panel.setAttribute('popover', 'manual');
    panel.showPopover();
    const follow = (e) => {
      if (!details.open || panel.classList.contains('at-pointer') || sheet() || (e.target instanceof Node && panel.contains(e.target))) return;
      const key = details.querySelector(':scope > summary');
      if (key && !key.hidden && !seen(key)) {
        if (panel.contains(document.activeElement)) key.focus({ preventScroll: true });
        details.open = false;
      } else place(details, panel);
    };
    addEventListener('scroll', follow, true);
    addEventListener('resize', follow);
    const back = () => {      // the toggle of the opening comes too (it is queued): only the closing ends it
      if (details.open) return;
      details.removeEventListener('toggle', back);
      removeEventListener('scroll', follow, true);
      removeEventListener('resize', follow);
      ground?.remove();
      try { panel.hidePopover(); } catch { /* it was closed already */ }
      panel.removeAttribute('popover');
      for (const s of STYLES) panel.style[s] = '';
    };
    details.addEventListener('toggle', back);
  }
  if (panel.classList.contains('at-pointer') || sheet()) return;     // the pointer's place is set by openMenuAt
  place(details, panel);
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
  // The pointer's place ends with this opening: when the list closes, or when its key is pressed. Not with the first toggle: the one of the opening is queued and comes after this line, and a close and a new press in one go send only one.
  details.addEventListener('toggle', closed);
  details.querySelector(':scope > summary')?.addEventListener('click', pressed);
}

const closed = (e) => { if (!e.currentTarget.open) unpoint(e.currentTarget); };
const pressed = (e) => unpoint(e.currentTarget.parentElement);

function unpoint(details) {
  details.removeEventListener('toggle', closed);
  details.querySelector(':scope > summary')?.removeEventListener('click', pressed);
  const panel = details.querySelector('.menu');
  panel.classList.remove('at-pointer');
  panel.style.left = panel.style.top = panel.style.right = panel.style.bottom = '';
}
