// Sorting the keys of the taskbar by dragging (the owner's reference of 22 Dec), on the shared drag helper (Drag.js: a mouse after a few pixels, a finger after a long press). A copy of the key follows the pointer, the others slide aside
// (FLIP, 135 ms; none with reduced motion), the bar scrolls when the copy is near its ends, and a copy carried more than ~68 px above or below the bar turns pale and is not dropped. What a place is (the index, the limits) is
// DeskModel.js; this only draws it. The caller says which items there are (items), what each is called (name) and what a drop means (onDrop gets the names in the new order; room is the box a copy may be dropped in when it is wider than the bar that scrolls); the order is kept by the caller, never here.
import { dragGesture } from './Drag.js';
import { sortValid, edgeScroll, sortIndex, moveTo } from './DeskModel.js';

const FLIP_MS = 135;

export function sortRow(e, o) {
  const { item, bar } = o;
  let ghost = null, nodes = [], widths = [], start = 0, index = 0, scroll0 = 0, valid = true, frame = 0, at = null, gap = 0;

  const cleanup = () => {
    cancelAnimationFrame(frame);
    frame = 0;
    ghost?.remove();
    ghost = null;
    item.classList.remove('d-sorting');
    o.desk.classList.remove('d-sort-on');
    for (const n of nodes) n.style.order = '';
  };

  // the copy follows the pointer; the place it has reached is shown by the order of the others
  const update = () => {
    frame = 0;
    if (!ghost || !at) return;
    if (!item.isConnected) { gesture.cancel(); return; }
    const box = bar.getBoundingClientRect();
    const dx = at.x - at.fromX, dy = at.y - at.fromY;
    ghost.style.translate = dx + 'px ' + dy + 'px';
    const room = o.room?.getBoundingClientRect() ?? box;      // the keys are only as wide as they are: the whole taskbar takes the drop
    valid = sortValid(dy, at.x, room.left, room.right);
    ghost.style.opacity = valid ? '1' : '.45';
    const step = valid ? edgeScroll(at.x, box.left, box.right) : 0;
    const before = bar.scrollLeft;
    if (step) bar.scrollLeft += step;
    const to = valid ? sortIndex(start, dx + bar.scrollLeft - scroll0, widths, gap) : start;
    if (to !== index) {
      const lefts = nodes.map((n) => n.getBoundingClientRect().left);
      moveTo(nodes, start, to).forEach((n, i) => { n.style.order = String(i); });
      index = to;
      if (!matchMedia('(prefers-reduced-motion: reduce)').matches) {
        nodes.forEach((n, i) => {
          const shift = lefts[i] - n.getBoundingClientRect().left;
          if (shift && n !== item) n.animate([{ translate: shift + 'px 0' }, { translate: '0px 0' }], { duration: FLIP_MS, easing: 'ease-out' });
        });
      }
    }
    if (bar.scrollLeft !== before) frame = requestAnimationFrame(update);      // the bar is still scrolling: go on
  };

  const gesture = dragGesture(e, {
    onStart(p) {
      nodes = o.items();
      start = index = nodes.indexOf(item);
      if (start < 0) { gesture.cancel(); return; }
      o.onStart?.();
      scroll0 = bar.scrollLeft;
      const cs = getComputedStyle(bar);
      gap = parseFloat(cs.columnGap) || 0;
      widths = nodes.map((n) => { const s = getComputedStyle(n); return n.getBoundingClientRect().width + (parseFloat(s.marginLeft) || 0) + (parseFloat(s.marginRight) || 0); });
      const r = item.getBoundingClientRect();
      ghost = item.cloneNode(true);
      ghost.classList.add('d-keyghost');
      ghost.removeAttribute('id');
      for (const n of ghost.querySelectorAll('[id], b-menu, .d-strokes')) n.removeAttribute('id');
      ghost.inert = true;
      Object.assign(ghost.style, { top: r.top + 'px', left: r.left + 'px', width: r.width + 'px', height: r.height + 'px' });
      o.desk.append(ghost);
      item.classList.add('d-sorting');
      o.desk.classList.add('d-sort-on');
      at = p;
      update();
    },
    onMove(p) { at = p; update(); },
    onEnd(p, cancelled) {
      const commit = !cancelled && valid && item.isConnected && index !== start;
      const order = commit ? moveTo(nodes, start, index) : null;
      cleanup();
      if (order) o.onDrop(order.map(o.name));
    },
    onTap() { o.onTap?.(); },
  });
  return gesture;
}
