// Pull to refresh in a program of the phone shell (decision 1132): a browser has none inside a frame and would reload the whole desk, so dock.js loads this in the shell's frames only. A finger that goes down from a page that stands at
// its top, far enough and let go, loads this page again (a guard against leaving asks first, as on any reload). Nothing is taken from the page: the listeners are passive, and whatever scrolls, draws, drags or has its own swipe wins.
export const PULL = 96;                  // px a finger goes down before letting go reloads
const OWN = 'input, textarea, select, canvas, video, [contenteditable]:not([contenteditable="false"]), [draggable="true"], dialog[open], :popover-open';

/** whether a pull that starts on <target> may reload: nothing above it is scrolled or keeps the up and down of a finger for itself, and it is no field, surface, dialog or menu */
export function mayPull(target, style) {
  if (!target?.closest || target.closest(OWN)) return false;
  for (let el = target; el; el = el.parentElement) {
    if (el.scrollTop > 0) return false;
    const action = style(el).touchAction;
    if (action === 'none' || action === 'pan-x') return false;
  }
  return true;
}

/** where the finger is after moving by dx and dy: null, no pull (any more), else whether letting go reloads */
export const pullAt = (dx, dy) => (dy < 0 || Math.abs(dx) > Math.max(12, dy / 2) ? null : dy >= PULL);

if (typeof document !== 'undefined' && document.body) {
  let start = null, armed = false, mark = null;
  const show = () => {
    if (!armed) { mark?.remove(); mark = null; return; }
    if (mark) return;
    mark = document.createElement('div');
    mark.className = 'b-pull';
    mark.setAttribute('aria-hidden', 'true');
    mark.textContent = '\u21bb';
    document.body.append(mark);
  };
  const end = () => { start = null; armed = false; show(); };
  addEventListener('touchstart', (e) => {
    end();
    const t = e.touches[0];
    if (e.touches.length === 1 && mayPull(e.target, getComputedStyle)) start = { x: t.clientX, y: t.clientY };
  }, { passive: true });
  addEventListener('touchmove', (e) => {
    if (!start) return;
    const at = e.touches.length === 1 && !e.defaultPrevented ? pullAt(e.touches[0].clientX - start.x, e.touches[0].clientY - start.y) : null;
    if (at === null) { end(); return; }
    armed = at;
    show();
  }, { passive: true });
  document.addEventListener('scroll', end, { capture: true, passive: true });
  addEventListener('touchcancel', end, { passive: true });
  addEventListener('touchend', () => { const go = armed; end(); if (go) location.reload(); }, { passive: true });
}
