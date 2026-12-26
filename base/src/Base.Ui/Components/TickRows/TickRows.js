// <b-tickrows>: a press on a box posts its form in the background and the row turns at once; the page hears "tickrow" (detail: { row, on }) and counts along. Without script the button posts the whole page.
import { sendForm } from './AutoSave.js';

class BTickRows extends HTMLElement {
  #on = (e) => this.#press(e);
  connectedCallback() { this.addEventListener('click', this.#on); }
  disconnectedCallback() { this.removeEventListener('click', this.#on); }

  async #press(e) {
    const box = e.target.closest?.('.tickrow-box');
    if (!box || !box.form || box.dataset.busy) return;
    e.preventDefault();
    const row = box.closest('.tickrow');
    const on = box.getAttribute('aria-checked') === 'false';
    const paint = (now) => { box.setAttribute('aria-checked', now ? 'true' : 'false'); row.classList.toggle('off', !now); };
    paint(on);
    box.dataset.busy = '1';
    try {
      // "tick" says which way the box was turned; without script the box was on, so a press means "take it off"
      await sendForm(box.form, { [box.name]: box.value, tick: on ? '1' : '0' });
      row.dispatchEvent(new CustomEvent('tickrow', { bubbles: true, detail: { row, on } }));
    } catch {
      paint(!on);
    } finally {
      delete box.dataset.busy;
    }
  }
}

customElements.define('b-tickrows', BTickRows);
