// Time grids (decision 947): a tap on an empty time opens the new-entry address of its column as a dialog, and a mouse moves or stretches a block that has a form. The server decides; nothing is kept here.
import { h } from './dom.js';

const STEP = 15, SLOT = 30, MOVED = 8, DRAG = 4;

export const clock = (minute) => String(Math.floor(minute / 60)).padStart(2, '0') + ':' + String(minute % 60).padStart(2, '0');
export const snap = (minute) => Math.round(minute / STEP) * STEP;
// the half hour a tap falls in, inside the window
export const slotAt = (minute, from, to) => Math.max(from, Math.min(to - SLOT, Math.floor(minute / SLOT) * SLOT));

// where a moved block starts and ends: the pointer's minute less where it was grabbed, in quarters, inside the window (a block that already stood outside may stay there)
export function moved(pointer, grab, start, length, from, to) {
  const low = Math.min(from, start), high = Math.max(to, start + length);
  const at = Math.max(low, Math.min(high - length, snap(pointer - grab)));
  return { start: at, end: at + length };
}

export function sized(pointer, grab, start, length, to) {
  const high = Math.max(to, start + length);
  return { start, end: Math.max(start + STEP, Math.min(high, snap(pointer + grab))) };
}

const inside = (grid, el) => el.closest('.calgrid') === grid;

function listen(host, grid, signal) {
  const tg = grid.querySelector('.tg');
  const from = Number(host.dataset.from), to = Number(host.dataset.to), rows = (to - from) / STEP;
  const forms = [...host.querySelectorAll(':scope > form')];
  const tracks = () => [...tg.querySelectorAll('.tg-track')];
  const minuteAt = (track, y) => { const r = track.getBoundingClientRect(); return from + ((y - r.top) / r.height) * (to - from); };
  const on = { signal };

  // ---- a tap on an empty time ----
  let down = null, mark = null;
  const unmark = () => { mark?.remove(); mark = null; };
  tg.addEventListener('pointerdown', (e) => {
    unmark();
    down = { x: e.clientX, y: e.clientY, sx: scrollX, sy: scrollY, busy: getSelection()?.isCollapsed === false || !!document.querySelector(':popover-open') };
  }, on);
  tg.addEventListener('click', (e) => {
    const track = e.target instanceof Element ? e.target.closest('.tg-track[data-slot]') : null;
    const was = down;
    down = null;
    if (!track || !was || was.busy || e.defaultPrevented || e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return;
    if (Math.hypot(e.clientX - was.x, e.clientY - was.y) > MOVED || Math.abs(scrollX - was.sx) > 1 || Math.abs(scrollY - was.sy) > 1 || getSelection()?.isCollapsed === false) return;
    const minute = slotAt(minuteAt(track, e.clientY), from, to);
    mark = h('div', { class: `tg-mark ${[...track.classList].find((c) => c.startsWith('tg-c-'))} tg-r-${(minute - from) / STEP + 1} tg-s-${SLOT / STEP}`, 'aria-hidden': 'true' });
    tg.append(mark);
    const link = h('a', { href: track.dataset.slot.replaceAll('{time}', encodeURIComponent(clock(minute)).replaceAll('%3A', ':')), 'data-dialog': true, hidden: true });
    host.append(link);
    link.click();
    link.remove();
  }, on);
  document.addEventListener('close', unmark, { capture: true, signal });

  // ---- moving and stretching, with a mouse or a pen on a wide screen ----
  if (!forms.length) return;
  const wide = matchMedia('(min-width: 900px)');
  for (const block of tg.querySelectorAll('.tg-block[data-mv]')) {
    block.classList.add('can-move');
    block.append(h('i', { class: 'tg-grip', 'aria-hidden': 'true' }));
  }
  let drag = null, pending = null;

  const clear = () => {
    pending?.ghost.remove();
    pending?.block.classList.remove('is-moving');
    pending = null;
  };

  // the day's name as its head writes it ("Do 24")
  const dayName = (column) => {
    const head = grid.querySelectorAll('.gh > .gd')[column];
    return head ? [head.querySelector('.gd-w'), head.querySelector('.gd-n')].map((n) => n?.textContent.trim()).join(' ') : '';
  };

  const paint = () => {
    const all = tracks();
    if (drag.kind === 'move') {
      // the column under the pointer, else the nearest one
      const at = all.findIndex((t) => drag.x < t.getBoundingClientRect().right);
      drag.column = at < 0 ? all.length - 1 : at;
    }
    const pointer = minuteAt(all[drag.column], drag.y);
    drag.to = drag.kind === 'move' ? moved(pointer, drag.grab, drag.start, drag.length, from, to) : sized(pointer, drag.grab, drag.start, drag.length, to);
    const row = Math.max(1, Math.min(rows, Math.floor((drag.to.start - from) / STEP) + 1));
    const span = Math.max(1, Math.min(rows - row + 1, Math.ceil((drag.to.end - drag.to.start) / STEP)));
    const cat = [...drag.block.classList].find((c) => c.startsWith('cat-')) || '';
    drag.ghost.className = `tg-ghost ${cat} tg-c-${drag.column + 2} tg-r-${row} tg-s-${span}` + (row <= 3 ? ' at-top' : '') + (drag.column >= all.length - 2 && all.length > 2 ? ' at-right' : '');
    const day = drag.column === drag.home ? '' : dayName(drag.column) + ', ';
    drag.words.textContent = day + clock(drag.to.start) + '–' + clock(drag.to.end);
  };

  const stop = () => {
    document.body.classList.remove('tg-dragging', 'tg-sizing');
    drag = null;
  };
  const cancel = () => {
    if (drag?.started) { drag.ghost.remove(); drag.block.classList.remove('is-moving'); swallow(); }
    stop();
  };
  // the click that ends a drag is not a click on the block's link
  const swallow = () => {
    const eat = (e) => { e.preventDefault(); e.stopImmediatePropagation(); };
    addEventListener('click', eat, { capture: true, once: true, signal });
    setTimeout(() => removeEventListener('click', eat, { capture: true }), 0);
  };

  tg.addEventListener('pointerdown', (e) => {
    const block = e.target instanceof Element ? e.target.closest('.tg-block[data-mv]') : null;
    if (!block || !inside(grid, block) || pending || e.button !== 0 || e.pointerType === 'touch' || !wide.matches || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return;
    const all = tracks();
    const home = all.findIndex((t) => [...t.classList].some((c) => c.startsWith('tg-c-') && block.classList.contains(c)));
    if (home < 0) return;
    e.preventDefault();         // no text is selected and no link is dragged
    const start = Number(block.dataset.start), length = Number(block.dataset.len);
    const kind = e.target.closest('.tg-grip') ? 'size' : 'move';
    const pointer = minuteAt(all[home], e.clientY);
    drag = { block, form: forms[Number(block.dataset.mv)], kind, home, column: home, start, length, grab: kind === 'move' ? pointer - start : start + length - pointer, x: e.clientX, y: e.clientY, fx: e.clientX, fy: e.clientY, id: e.pointerId, started: false };
  }, on);

  addEventListener('pointermove', (e) => {
    if (!drag || e.pointerId !== drag.id) return;
    if (!(e.buttons & 1)) { cancel(); return; }          // the button came up where no event reached us
    drag.x = e.clientX;
    drag.y = e.clientY;
    if (!drag.started) {
      if (Math.hypot(drag.x - drag.fx, drag.y - drag.fy) < DRAG) return;
      drag.started = true;
      drag.words = h('span', { class: 'tg-ghost-t' });
      // the ghost has its cell from the start: an item without one would add a row to the grid and shrink the others
      drag.ghost = h('div', { class: `tg-ghost tg-c-${drag.home + 2} tg-r-1 tg-s-1`, 'aria-hidden': 'true' }, drag.words);
      tg.append(drag.ghost);
      drag.block.classList.add('is-moving');
      document.body.classList.add('tg-dragging');
      if (drag.kind === 'size') document.body.classList.add('tg-sizing');
    }
    paint();
  }, on);
  addEventListener('scroll', () => { if (drag?.started) paint(); }, { capture: true, passive: true, signal });

  addEventListener('pointerup', (e) => {
    if (!drag || e.pointerId !== drag.id) return;
    if (!drag.started) { stop(); return; }
    const d = drag;
    swallow();
    stop();
    if (d.column === d.home && d.to.start === d.start && d.to.end === d.start + d.length) { d.ghost.remove(); d.block.classList.remove('is-moving'); return; }
    const set = (name, value) => { d.form.elements.namedItem(name).value = value; };
    set('day', tracks()[d.column].dataset.date);
    set('start', clock(d.to.start));
    set('end', clock(d.to.end));
    pending = d;
    d.form.requestSubmit();
  }, on);

  addEventListener('pointercancel', cancel, on);
  addEventListener('keydown', (e) => { if (e.key === 'Escape' && drag) { e.preventDefault(); cancel(); } }, { capture: true, signal });
  // the answer: taken, the page loads again with the block in its new place; a question or a refusal, the block is where it was
  host.addEventListener('base:answered', (e) => { if (e.detail !== 'to') clear(); }, { capture: true, signal });
}

if (typeof customElements !== 'undefined') {
  customElements.define('b-timegrid', class extends HTMLElement {
    #stop = null;

    connectedCallback() {
      const grid = this.closest('.calgrid');
      if (!grid?.querySelector('.tg')) return;
      this.#stop = new AbortController();
      listen(this, grid, this.#stop.signal);
    }

    disconnectedCallback() { this.#stop?.abort(); }
  });
}
