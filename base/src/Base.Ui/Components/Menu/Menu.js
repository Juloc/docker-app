// <b-menu>: wraps the <details> of a menu or a split button. The browser already opens and closes it by its button; this adds what a person expects of a menu: it closes on a press outside it, on Escape (focus goes
// back to its button) and when the keyboard leaves it. Without the script the menu still works, it just stays open until its button is pressed again. No shadow DOM, nothing is moved or measured (no layout shift).
class BMenu extends HTMLElement {
  #outside = (e) => {
    for (const d of this.querySelectorAll('details[open]')) if (!d.contains(e.target)) d.open = false;
  };

  #key = (e) => {
    if (e.key !== 'Escape') return;
    for (const d of this.querySelectorAll('details[open]')) {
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
    const m = d instanceof HTMLDetailsElement ? d.querySelector(':scope > .menu') : null;
    if (!m) return;
    m.style.translate = '';
    if (!d.open) return;
    const r = m.getBoundingClientRect(), w = document.documentElement.clientWidth;
    const dx = r.left < 8 ? 8 - r.left : r.right > w - 8 ? w - 8 - r.right : 0;
    if (dx) m.style.translate = dx + 'px 0';
  };

  connectedCallback() {
    this.addEventListener('toggle', this.#keep, true);
    document.addEventListener('pointerdown', this.#outside, true);
    this.addEventListener('keydown', this.#key);
    this.addEventListener('focusout', this.#leave);
  }

  disconnectedCallback() {
    this.removeEventListener('toggle', this.#keep, true);
    document.removeEventListener('pointerdown', this.#outside, true);
    this.removeEventListener('keydown', this.#key);
    this.removeEventListener('focusout', this.#leave);
  }
}

customElements.define('b-menu', BMenu);
