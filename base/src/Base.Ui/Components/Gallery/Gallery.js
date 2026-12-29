// <b-gallery>: the large picture of a gallery (CODE-06). Without this script every card and preview is a link to the full picture. Form A: a tap on a card shows it large in a popover. Form B: arrows, a tap on a preview and a swipe change the large picture.
// The arrow keys step in both. In form A, Back closes the large picture first (Step.js, decision 1067).

import { opened } from './Step.js';

const SWIPE_PX = 40;

class BGallery extends HTMLElement {
  #at = 0;
  #from = null;
  #events = null;

  connectedCallback() {
    this.#events = new AbortController();
    const on = { signal: this.#events.signal };
    const box = this.querySelector('.gal-lb');
    let step = null;
    // toggle, not the click: a press beside the large picture and Escape close it too
    box?.addEventListener('toggle', (e) => {
      if (e.newState === 'open') step ??= opened({ el: box, close: () => box.hidePopover() });
      else { step?.done(); step = null; }
    }, on);
    this.addEventListener('click', (e) => this.#click(e), on);
    this.addEventListener('keydown', (e) => {
      if ((e.key !== 'ArrowLeft' && e.key !== 'ArrowRight') || (!this.classList.contains('f-b') && !this.querySelector('.gal-lb:popover-open'))) return;
      e.preventDefault();
      this.#show(this.#at + (e.key === 'ArrowRight' ? 1 : -1));
    }, on);
    const stage = this.querySelector('.gal-stage');
    stage?.addEventListener('pointerdown', (e) => { this.#from = e.clientX; stage.setPointerCapture(e.pointerId); }, on);
    stage?.addEventListener('pointerup', (e) => { if (this.#from !== null && Math.abs(e.clientX - this.#from) > SWIPE_PX) this.#show(this.#at + (e.clientX < this.#from ? 1 : -1)); this.#from = null; }, on);
    stage?.addEventListener('pointercancel', () => { this.#from = null; }, on);
  }

  disconnectedCallback() { this.#events?.abort(); }

  #links() { return [...this.querySelectorAll('.gal-item, .gal-strip a, [data-shot]')]; }

  #click(e) {
    const step = e.target.closest('button[data-step]');
    if (step) { this.#show(this.#at + Number(step.dataset.step)); return; }
    const box = this.querySelector('.gal-lb');
    if (e.target.closest('button[data-close]')) { box?.hidePopover(); return; }
    const link = e.target.closest('.gal-item, .gal-strip a, [data-shot]');
    if (!link || e.button || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return;
    e.preventDefault();
    this.#show(this.#links().indexOf(link));
    if (box) { link.focus({ preventScroll: true }); box.showPopover(); box.querySelector('button[data-close]').focus(); }
  }

  #show(to) {
    const links = this.#links();
    const count = links.length;
    if (!count) return;
    this.#at = (to + count) % count;
    const link = links[this.#at], thumb = link.querySelector('img');
    const name = link.querySelector('.gal-cap')?.textContent ?? thumb.alt;
    const big = this.querySelector('.gal-stage > img, .gal-lb > img');
    big.src = link.getAttribute('href');
    big.alt = name;
    this.querySelector('.gal-nav > b').textContent = name;
    if (this.classList.contains('f-b')) {
      links.forEach((l, i) => {
        l.classList.toggle('on', i === this.#at);
        if (i === this.#at) l.setAttribute('aria-current', 'true'); else l.removeAttribute('aria-current');
      });
    }
  }
}

customElements.define('b-gallery', BGallery);
