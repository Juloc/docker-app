// <b-table>: what a table of the base does with script (CODE-06). Without it the rows are links and forms and work as they are.
//  1. A click anywhere on a row opens the row's link (not on a button, link or control inside it).
//  2. Choosing several rows (0.x selection.mode 'button'): the check boxes are hidden until "Select" is pressed; a bar shows how many are chosen and holds copies of the bulk buttons; Escape or "Done"
//     ends it. The check boxes and the buttons belong to a form beside the table, so the action is a normal form POST: this script never sends anything.
// The words (the count, "Done", the labels) come from data- attributes written by the server.
import { h, icon, word } from './dom.js';

const INSIDE = 'a, button, input, label, select, textarea, summary, [role="button"], .t-acts';

class BTable extends HTMLElement {
  #bar = null;
  #text = null;
  #select = null;
  #all = null;
  #label = '';
  #onClick = (e) => this.#click(e);
  #onKey = (e) => {
    if (e.key !== 'Escape' || e.defaultPrevented || e.target.closest?.('.dd-list, .menu')) return;
    this.#setSelecting(false);
  };

  connectedCallback() {
    this.addEventListener('click', this.#onClick);
    if (this.classList.contains('has-select')) this.#startChoosing();
  }

  disconnectedCallback() {
    this.removeEventListener('click', this.#onClick);
    document.removeEventListener('keydown', this.#onKey);
    this.#closeBar();
  }

  #boxes() { return [...this.querySelectorAll('tbody input.t-check')]; }

  #click(e) {
    const row = e.target.closest('tr.t-row');
    if (!row || !this.contains(row) || e.target.closest(INSIDE)) return;
    if (getSelection()?.toString()) return;                                  // somebody is selecting text, not opening the row
    if (this.classList.contains('selecting')) {
      const box = row.querySelector('input.t-check');
      if (box) { box.checked = !box.checked; this.#changed(); }
      return;
    }
    const link = row.querySelector('td.c-title a[href]');
    if (!link) { row.querySelector('input.t-fold-in')?.click(); return; }                        // a row with a detail and no link: a click opens the detail
    if (e.ctrlKey || e.metaKey || e.shiftKey || link.target === '_blank') window.open(link.href, '_blank', 'noopener');
    else location.assign(link.href);
  }

  #startChoosing() {
    this.#select = this.querySelector('[data-select]');
    if (!this.#select) return;
    this.#label = this.#select.textContent;
    this.#select.addEventListener('click', () => this.#setSelecting(!this.classList.contains('selecting')));
    const head = this.querySelector('thead th.c-sel');
    if (head) {
      this.#all = h('input', { class: 't-check', type: 'checkbox', 'aria-label': word(this, 'all') });
      this.#all.addEventListener('change', () => { for (const box of this.#boxes()) box.checked = this.#all.checked; this.#changed(); });
      head.append(this.#all);
    }
    for (const box of this.#boxes()) box.addEventListener('change', () => this.#changed());
  }

  #setSelecting(on) {
    if (this.classList.contains('selecting') === on) return;
    this.classList.toggle('selecting', on);
    this.#select.textContent = on ? word(this, 'done') : this.#label;
    this.#select.setAttribute('aria-pressed', String(on));
    if (on) document.addEventListener('keydown', this.#onKey);
    else {
      document.removeEventListener('keydown', this.#onKey);
      for (const box of this.#boxes()) box.checked = false;
      this.#changed();
    }
  }

  #changed() {
    const boxes = this.#boxes(), n = boxes.filter((b) => b.checked).length;
    for (const box of boxes) box.closest('tr').classList.toggle('selected', box.checked);
    if (this.#all) { this.#all.checked = n > 0 && n === boxes.length; this.#all.indeterminate = n > 0 && n < boxes.length; }
    if (n === 0) { this.#closeBar(); return; }
    if (!this.#bar) this.#openBar();
    this.#text.textContent = word(this, 'selected').replace('{n}', String(n));
  }

  #openBar() {
    this.#text = h('span', { class: 'selection-bar-text', 'aria-live': 'polite' });
    const clear = h('button', { class: 'btn icon-only', type: 'button', 'aria-label': word(this, 'clear'), title: word(this, 'clear') }, icon(this, 'x'));
    clear.addEventListener('click', () => this.#setSelecting(false));
    // the bar holds copies of the bulk buttons: they keep their form, name and value, so pressing one sends the form beside the table
    const actions = [...this.querySelectorAll('.bulk-actions button')].map((b) => b.cloneNode(true));
    this.#bar = h('div', { class: 'selection-bar', role: 'region' }, this.#text, ...actions, clear);
    document.body.append(this.#bar);
  }

  #closeBar() {
    if (this.#bar) { this.#bar.remove(); this.#bar = null; this.#text = null; }
  }
}

customElements.define('b-table', BTable);
