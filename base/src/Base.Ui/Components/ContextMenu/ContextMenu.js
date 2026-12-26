// <b-context data-context="app|dock|window|desk">: wraps a host and its Menu (<b-menu>). The Menu already works by its "⋯" (PAGE-01); this opens the same list at the pointer on a right click, on a long press
// (touch, 500 ms) and on the Menu key or Shift+F10, and the list takes the keyboard's focus so Escape closes it (Menu.js). No shadow DOM; the place of the list is set through the style object (the policy allows that).
import { openMenuAt } from './menu-at.js';

const LONG_PRESS = 500;
const SLOP = 8;

class BContext extends HTMLElement {
  #timer = 0;
  #from = null;
  #swallow = false;

  get #details() { return this.querySelector(':scope > b-menu > details'); }

  // is the event for this element and not for a context inside it (a dock item inside the dock), nor for the open list itself (the element may stand in a sheet that is a .menu of its own: the calendar list on a phone)
  #mine(e) { const list = e.target.closest('.menu'); return e.target.closest('b-context, [data-no-context]') === this && !(list && this.contains(list)); }

  #open(x, y) { openMenuAt(this.#details, x, y); }

  #cancel = () => { clearTimeout(this.#timer); this.#timer = 0; this.#from = null; };

  #contextmenu = (e) => {
    if (!this.#mine(e)) return;
    e.preventDefault();
    e.stopPropagation();
    // a key makes the browser's own contextmenu event with no place: the list opens at the item
    if (e.clientX === 0 && e.clientY === 0) { const r = e.target.getBoundingClientRect(); this.#open(r.left, r.bottom); } else this.#open(e.clientX, e.clientY);
  };

  #key = (e) => {
    if (!this.#mine(e) || !(e.key === 'ContextMenu' || (e.shiftKey && e.key === 'F10'))) return;
    e.preventDefault();
    e.stopPropagation();
    const r = e.target.getBoundingClientRect();
    this.#open(r.left, r.bottom);
  };

  #pointerdown = (e) => {
    if (e.pointerType === 'mouse' || !this.#mine(e)) return;
    this.#from = [e.clientX, e.clientY];
    this.#timer = setTimeout(() => {
      this.#swallow = true;                 // the release after the long press must not follow the link under the finger
      setTimeout(() => { this.#swallow = false; }, 800);   // ... and a release that never comes must not eat a later click
      const [x, y] = this.#from;
      this.#cancel();
      this.#open(x, y);
    }, LONG_PRESS);
  };

  #pointermove = (e) => {
    if (this.#from && Math.hypot(e.clientX - this.#from[0], e.clientY - this.#from[1]) > SLOP) this.#cancel();
  };

  #click = (e) => {
    if (!this.#swallow) return;
    this.#swallow = false;
    e.preventDefault();
    e.stopPropagation();
  };

  connectedCallback() {
    this.addEventListener('contextmenu', this.#contextmenu);
    this.addEventListener('keydown', this.#key);
    this.addEventListener('pointerdown', this.#pointerdown);
    this.addEventListener('pointermove', this.#pointermove);
    this.addEventListener('pointerup', this.#cancel);
    this.addEventListener('pointercancel', this.#cancel);
    this.addEventListener('click', this.#click, true);
  }

  disconnectedCallback() {
    this.#cancel();
    this.removeEventListener('contextmenu', this.#contextmenu);
    this.removeEventListener('keydown', this.#key);
    this.removeEventListener('pointerdown', this.#pointerdown);
    this.removeEventListener('pointermove', this.#pointermove);
    this.removeEventListener('pointerup', this.#cancel);
    this.removeEventListener('pointercancel', this.#cancel);
    this.removeEventListener('click', this.#click, true);
  }
}

customElements.define('b-context', BContext);
