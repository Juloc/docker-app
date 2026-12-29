// The place of an anchored popover (AnchoredPopover, decision 817): when a popover with class "anchored" opens, it is put above (or, with data-below, under) the button that opened it, aligned to the start, centre or end of the
// button (data-align) and kept inside the window with an 8 px margin. The button is the event's source (ToggleEvent.source) or, in a browser without it, the button whose popovertarget names the panel. The place goes through the
// style object (the policy allows that, SEC-02). A popover whose button is not in the desktop's taskbar (the bell of a phone) keeps the place its class gives it.
import { PHONE } from './PhoneShell.js';

export const MARGIN = 8, GAP = 8;

/** The pure part: where a panel of <size> goes for a button at <at> in a window of <view>. side: 'above' | 'below'; align: 'start' | 'center' | 'end'. */
export function place(at, size, view, side = 'above', align = 'end') {
  const raw = align === 'start' ? at.left : align === 'center' ? at.left + at.width / 2 - size.w / 2 : at.right - size.w;
  const left = Math.min(Math.max(raw, MARGIN), Math.max(MARGIN, view.w - size.w - MARGIN));
  const top = side === 'above' ? Math.max(MARGIN, at.top - GAP - size.h) : Math.min(at.bottom + GAP, Math.max(MARGIN, view.h - size.h - MARGIN));
  return { left: Math.round(left), top: Math.round(top) };
}

if (typeof document !== 'undefined') {
  document.addEventListener('beforetoggle', (e) => {
    const panel = e.target;
    if (e.newState !== 'open' || !(panel instanceof HTMLElement) || !panel.classList.contains('anchored')) return;
    if (matchMedia(PHONE).matches) { panel.classList.remove('placed'); return; }       // a phone's panels have their places in the stylesheet (decision 851), whoever opened them
    // the notices stand above the end of the taskbar: the cards' right edge on the bar's, a little above it (the owner, 21 Dec); the panel's padding is room for the shadows
    const bar = panel.classList.contains('d-notices') ? document.querySelector('.d-dock')?.getBoundingClientRect() : null;
    if (bar) {
      panel.classList.add('placed');
      Object.assign(panel.style, { left: 'auto', top: 'auto', right: Math.round(Math.max(8, innerWidth - bar.right) - 16) + 'px', bottom: Math.round(innerHeight - bar.top + 14 - 16) + 'px' });
      return;
    }
    const button = (e.source instanceof Element ? e.source : null) ?? document.querySelector(`[popovertarget="${CSS.escape(panel.id)}"]`);
    if (!button || !button.closest('.d-dock, .anchor-here, .d-start')) { panel.classList.remove('placed'); return; }
    const at = button.getBoundingClientRect();
    panel.classList.add('placed');
    // the size is not known before it is shown: place it once now (the old size is kept from the last time), and again when it is shown
    const put = () => {
      const size = { w: panel.offsetWidth, h: panel.offsetHeight };
      const p = place(at, size, { w: innerWidth, h: innerHeight }, panel.hasAttribute('data-below') ? 'below' : 'above', panel.dataset.align ?? 'end');
      panel.style.left = p.left + 'px';
      panel.style.top = p.top + 'px';
    };
    put();
    requestAnimationFrame(put);
  }, true);
}
