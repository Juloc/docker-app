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

  connectedCallback() {
    document.addEventListener('pointerdown', this.#outside, true);
    this.addEventListener('keydown', this.#key);
    this.addEventListener('focusout', this.#leave);
  }

  disconnectedCallback() {
    document.removeEventListener('pointerdown', this.#outside, true);
    this.removeEventListener('keydown', this.#key);
    this.removeEventListener('focusout', this.#leave);
  }
}

customElements.define('b-menu', BMenu);
