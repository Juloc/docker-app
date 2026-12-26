// <b-menu>: wraps the <details> of a menu or a split button. The browser already opens and closes it by its button; this adds what a person expects of a menu: it closes on a press outside it, on Escape (focus goes
// back to its button) and when the keyboard leaves it, and lifts every list that hangs under a key to the top layer (menu-at.js), so no card or box cuts it. Without the script the menu still works, it just stays open until its button is pressed
// again. No shadow DOM; the list is measured once it is open, the page itself does not move (no layout shift).
import { topLayer, panelOf, floorOf } from './menu-at.js';

// Only where the list did not go to the top layer (a menu of the desk): one that runs past the lower edge (a frame of the desk ends above the phone's back and home, which would cover it) opens upwards instead, when there is room for it there.
function up(d, m) {
  const button = d.querySelector(':scope > summary');
  if (!button || getComputedStyle(m).position !== 'absolute') return;
  const floor = floorOf();
  const b = button.getBoundingClientRect(), h = m.offsetHeight;
  if (b.bottom + 8 + h > floor && b.top - 8 - h >= 8) m.classList.add('up');
}

// A press on the ground behind a phone's sheet (menu-at.js puts it beside the list).
const ground = (d, e) => e.target?.className === 'menu-scrim' && e.target.parentElement === d;

class BMenu extends HTMLElement {
  #outside = (e) => {
    for (const d of this.querySelectorAll('details[open]')) {
      if (ground(d, e)) e.preventDefault();      // the focus stays; the click that follows closes (closed now, it would fall on what lies under)
      else if (!d.contains(e.target)) d.open = false;
    }
  };

  #press = (e) => {
    for (const d of this.querySelectorAll('details[open]')) {
      if (!ground(d, e)) continue;
      e.preventDefault();
      e.stopPropagation();      // nor a row that opens on a click
      d.open = false;
      d.querySelector('summary')?.focus({ preventScroll: true });
    }
  };

  // Escape closes the menu and nothing else: not the dialog or the window round it (the next Escape does)
  #key = (e) => {
    if (e.key !== 'Escape') return;
    for (const d of this.querySelectorAll('details[open]')) {
      e.preventDefault();
      e.stopPropagation();
      d.open = false;
      d.querySelector('summary')?.focus();
    }
  };

  #leave = (e) => {
    if (e.relatedTarget && !this.contains(e.relatedTarget)) for (const d of this.querySelectorAll('details[open]')) d.open = false;
  };

  // A05: a menu that opens beyond an edge of the screen is moved back inside it (8 px from the edge). Measured once when it opens, never while scrolling; without script the menu is as wide as the screen allows (the stylesheet).
  #keep = (e) => {
    const d = e.target;
    const m = d instanceof HTMLDetailsElement ? panelOf(d) : null;
    if (!m) return;
    m.style.translate = '';
    m.classList.remove('up');
    if (!d.open) { m.style.left = m.style.top = m.style.right = m.style.bottom = ''; return; }
    topLayer(d);                                   // to the top layer (2.0.1)
    if (m.matches(':popover-open') || !m.classList.contains('menu')) return;        // placed by topLayer, inside the window already
    up(d, m);
    const r = m.getBoundingClientRect(), w = document.documentElement.clientWidth;
    const dx = r.left < 8 ? 8 - r.left : r.right > w - 8 ? w - 8 - r.right : 0;
    if (dx) m.style.translate = dx + 'px 0';
  };

  connectedCallback() {
    this.addEventListener('toggle', this.#keep, true);
    document.addEventListener('pointerdown', this.#outside, true);
    this.addEventListener('keydown', this.#key);
    this.addEventListener('click', this.#press);
    this.addEventListener('focusout', this.#leave);
  }

  disconnectedCallback() {
    this.removeEventListener('toggle', this.#keep, true);
    document.removeEventListener('pointerdown', this.#outside, true);
    this.removeEventListener('keydown', this.#key);
    this.removeEventListener('click', this.#press);
    this.removeEventListener('focusout', this.#leave);
  }
}

customElements.define('b-menu', BMenu);
