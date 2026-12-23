// The places a window snaps to and the six layouts of the picker, as pure functions (decision 820, no DOM). The zone names are the states of the server (DeskWindow.States), so a saved layout survives: the halves left and right, the quarters
// tl tr bl br, the thirds third1 to third3, the two thirds l23 and r23, and max (the whole work area). The rectangles fill the work area without a gap: a half and a half, three thirds, 2/3 and 1/3 meet on the same two lines.
export const ZONES = ['left', 'right', 'tl', 'tr', 'bl', 'br', 'third1', 'third2', 'third3', 'l23', 'r23'];

/** the six layouts of the picker, in the order the picker shows them (the old JulOS had the same six); each field is a zone, a click on it snaps the window there */
export const LAYOUTS = [
  { id: 'halves', zones: ['left', 'right'] },
  { id: 'thirds', zones: ['third1', 'third2', 'third3'] },
  { id: 'quarters', zones: ['tl', 'tr', 'bl', 'br'] },
  { id: 'twoone', zones: ['l23', 'third3'] },
  { id: 'onetwo', zones: ['third1', 'r23'] },
  { id: 'full', zones: ['max'] },
];

/** every zone a window can be snapped to, the whole area included */
export const SNAPS = [...ZONES, 'max'];

/**
 * The rectangle of a zone in an area { x, y, w, h } (pixels). Halves, quarters and thirds fill the area with no gap and no overlap (an odd width gives the right side the rest, an odd height the lower one);
 * the thirds and the two thirds divide at the same two lines, so l23 + third3 and third1 + r23 fit exactly.
 */
export function zoneRect(zone, area) {
  const lw = Math.floor(area.w / 2), th = Math.floor(area.h / 2);
  const t1 = Math.floor(area.w / 3), t2 = Math.floor((area.w * 2) / 3);
  const col = (right) => (right ? { x: area.x + lw, w: area.w - lw } : { x: area.x, w: lw });
  const row = (bottom) => (bottom ? { y: area.y + th, h: area.h - th } : { y: area.y, h: th });
  const span = (a, b) => ({ x: area.x + a, w: b - a, y: area.y, h: area.h });
  switch (zone) {
    case 'max': return { x: area.x, y: area.y, w: area.w, h: area.h };
    case 'left': case 'right': return { ...col(zone === 'right'), y: area.y, h: area.h };
    case 'tl': case 'tr': case 'bl': case 'br': return { ...col(zone[1] === 'r'), ...row(zone[0] === 'b') };
    case 'third1': return span(0, t1);
    case 'third2': return span(t1, t2);
    case 'third3': return span(t2, area.w);
    case 'l23': return span(0, t2);
    case 'r23': return span(t1, area.w);
    default: return null;
  }
}

/**
 * The place a pointer at (px, py) of the work area snaps a dragged window to: a corner a quarter, a side a half, the top fills; null in the middle. edge is the strip at the border, corner the size of a corner.
 */
export function zoneAt(px, py, size, { edge = 14, corner = 56 } = {}) {
  const l = px <= edge, r = px >= size.width - edge, t = py <= edge, b = py >= size.height - edge;
  const cl = px <= corner, cr = px >= size.width - corner, ct = py <= corner, cb = py >= size.height - corner;
  if ((l && ct) || (t && cl)) return 'tl';
  if ((r && ct) || (t && cr)) return 'tr';
  if ((l && cb) || (b && cl)) return 'bl';
  if ((r && cb) || (b && cr)) return 'br';
  return l ? 'left' : r ? 'right' : t ? 'max' : null;
}

/**
 * The place Alt+Shift+an arrow leads to, like Win+arrow: a half with Left/Right (back to normal from the other side), Up and Down from a half make a quarter, from a quarter they go to the other row; Up from the top fills,
 * Down from the bottom restores, Down from a free window minimises. state: 'normal' | a zone | 'max'; key: an ArrowXxx name. Result: a zone, 'max', 'normal' or 'min'.
 */
export function snapStep(state, key) {
  const halves = { left: ['tl', 'bl'], right: ['tr', 'br'] };
  if (key === 'ArrowLeft') return state === 'right' ? 'normal' : state === 'tr' ? 'tl' : state === 'br' ? 'bl' : state === 'tl' || state === 'bl' ? state : 'left';
  if (key === 'ArrowRight') return state === 'left' ? 'normal' : state === 'tl' ? 'tr' : state === 'bl' ? 'br' : state === 'tr' || state === 'br' ? state : 'right';
  if (key === 'ArrowUp') return state in halves ? halves[state][0] : state === 'bl' ? 'left' : state === 'br' ? 'right' : 'max';
  if (state in halves) return halves[state][1];
  if (state === 'tl') return 'left';
  if (state === 'tr') return 'right';
  return state === 'normal' ? 'min' : 'normal';
}

/** the layout the picker shows for a zone name (for the keyboard: the next field of the same row of diagrams) */
export const fieldsOf = () => LAYOUTS.flatMap((l) => l.zones.map((zone) => ({ layout: l.id, zone })));
