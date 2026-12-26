// The ONE drag helper of the desk (decision 817): a window by its title bar, a window by its edge, an icon of the wall. It owns what every drag needs and nothing of what a drag MEANS:
//   dragGesture(pointerdownEvent, { slop, hold, onStart(p), onMove(p), onEnd(p, cancelled), onTap(p) }) -> { cancel() }
// A mouse or a pen starts when the pointer has moved <slop> px; a finger starts after a long press of <hold> ms without moving more than TOUCH_SLOP (a swipe before that is a scroll, not a drag) and gives a short buzz where
// the device has one; a finger that lets go without moving after the long press gets onTap (the callers open their context menu there). While the drag runs the text of the page cannot be selected and no ghost picture of
// a link or an image starts (the document gets the class `drag-on`, and dragstart and selectstart are cancelled), Escape cancels (onEnd with cancelled = true), a lost pointer cancels, and onMove is called at most once a frame
// with the newest point. After a drag the click that follows the release is swallowed once, so a window or an icon does not open by being dropped. Pure helpers (crossed, held) are exported for the tests; the rest touches the DOM
// only when a gesture runs.
export const SLOP = 4;                 // px a mouse must move before it is a drag
export const TOUCH_SLOP = 10;          // px a finger may move during the long press before the press is a swipe
export const HOLD = 420;               // ms of a long press

/** the pointer has moved at least <slop> px from where it went down */
export const crossed = (from, to, slop = SLOP) => Math.hypot(to.x - from.x, to.y - from.y) >= slop;

/** a finger is still "holding": it has not moved more than TOUCH_SLOP from where it went down */
export const held = (from, to) => Math.hypot(to.x - from.x, to.y - from.y) <= TOUCH_SLOP;

let swallowUntil = 0;
const swallowClick = (e) => {
  if (performance.now() > swallowUntil) return;
  swallowUntil = 0;
  e.preventDefault();
  e.stopPropagation();
};

export function dragGesture(e, opts) {
  const slop = opts.slop ?? SLOP;
  const touch = e.pointerType === 'touch';
  const hold = touch ? (opts.hold ?? HOLD) : 0;
  const id = e.pointerId;
  const from = { x: e.clientX, y: e.clientY };
  let at = { x: e.clientX, y: e.clientY, ev: e };
  let started = false, done = false, timer = 0, frame = 0, waiting = touch && hold > 0;
  const point = (ev) => ({ x: ev.clientX, y: ev.clientY, dx: ev.clientX - from.x, dy: ev.clientY - from.y, ev, touch, fromX: from.x, fromY: from.y });
  const block = (ev) => ev.preventDefault();
  const still = (ev) => { if (started && ev.cancelable) ev.preventDefault(); };

  const begin = () => {
    started = true;
    waiting = false;
    document.documentElement.classList.add('drag-on');
    document.addEventListener('dragstart', block, true);
    document.addEventListener('selectstart', block, true);
    if (touch && navigator.vibrate) navigator.vibrate(12);
    getSelection()?.removeAllRanges();
    opts.onStart?.(point(at.ev));
  };
  const paint = () => { frame = 0; if (started && !done) opts.onMove?.(point(at.ev)); };

  const move = (ev) => {
    if (ev.pointerId !== id || done) return;
    at = { x: ev.clientX, y: ev.clientY, ev };
    if (!started) {
      if (waiting) { if (!held(from, at)) finish(ev, true); return; }      // moved before the long press: a swipe, not a drag
      if (!crossed(from, at, slop)) return;
      begin();
    }
    if (ev.cancelable) ev.preventDefault();
    if (!frame) frame = requestAnimationFrame(paint);
  };
  const up = (ev) => { if (ev.pointerId === id) finish(ev, false); };
  const lost = (ev) => { if (ev.pointerId === id) finish(ev, true); };
  const esc = (ev) => { if (ev.key === 'Escape' && started) { ev.preventDefault(); ev.stopPropagation(); finish(null, true); } };
  const menu = (ev) => { if (touch) { ev.preventDefault(); ev.stopImmediatePropagation(); } };      // the long press of a finger is ours: neither the browser's menu nor a menu host's (ContextMenu.js) opens while it carries something

  function finish(ev, cancelled) {
    if (done) return;
    done = true;
    clearTimeout(timer);
    if (frame) cancelAnimationFrame(frame);
    removeEventListener('touchmove', still, { capture: true });
    removeEventListener('pointermove', move, true);
    removeEventListener('pointerup', up, true);
    removeEventListener('pointercancel', lost, true);
    removeEventListener('keydown', esc, true);
    removeEventListener('contextmenu', menu, true);
    const last = point((ev ?? at.ev));
    if (started) {
      document.documentElement.classList.remove('drag-on');
      document.removeEventListener('dragstart', block, true);
      document.removeEventListener('selectstart', block, true);
      if (!cancelled && !crossed(from, at, slop) && touch) { swallowUntil = performance.now() + 400; opts.onTap?.(last); opts.onEnd?.(last, true); return; }
      swallowUntil = performance.now() + 400;
      opts.onEnd?.(last, cancelled);
    } else opts.onAbort?.(last);
  }

  // a menu host around the item has a long press of its own: it is told that this press is not its (a cancel with no pointer of ours), at once and after the other listeners of the press ran
  if (touch) { const quiet = () => e.target?.dispatchEvent?.(new PointerEvent('pointercancel', { bubbles: true, pointerId: -1 })); quiet(); setTimeout(quiet, 0); }
  // once the finger carries something its moves are ours: without this the browser takes the first move for a scroll and ends the gesture (pointercancel). Before the long press is over the page still scrolls.
  if (touch) addEventListener('touchmove', still, { passive: false, capture: true });
  addEventListener('pointermove', move, true);
  addEventListener('pointerup', up, true);
  addEventListener('pointercancel', lost, true);
  addEventListener('keydown', esc, true);
  addEventListener('contextmenu', menu, true);
  if (waiting) timer = setTimeout(() => { timer = 0; if (!done) begin(); }, hold);
  return { cancel: () => finish(null, true), get started() { return started; } };
}

// the click after a drag belongs to the drag
if (typeof document !== 'undefined') document.addEventListener('click', swallowClick, true);
