// <b-picker>: what the category picker does with script (CODE-06). The page is a plain form with real radio buttons or check boxes and a plain GET search; this adds, over the same markup:
//  1. the tree narrows as you type (a row stays when its name or its parent's name holds the text; a root stays when a child does), and "No category matches" shows when nothing is left;
//  2. a single choice is finished by choosing (the form is sent as it would be by its button);
//  3. in a choice of several a root's tick ticks its whole subtree, and the button says how many are chosen;
//  4. a root with children can be folded.
// The words (fold, unfold, the count) come from data- attributes written by the server; nothing is sent but the page's own form.
import { h, icon, word } from './dom.js';

class BPicker extends HTMLElement {
  #multiple = false;
  #search = null;
  #list = null;
  #form = null;
  #submit = null;
  #nothing = null;

  connectedCallback() {
    this.#multiple = this.hasAttribute('data-multiple');
    this.#search = this.querySelector('input[type="search"]');
    this.#list = this.querySelector('.cp-list');
    this.#form = this.querySelector('form.stack');
    this.#submit = this.querySelector('.cp-submit');
    this.#nothing = this.querySelector('.cp-nothing');
    if (!this.#list || !this.#form) return;
    if (this.#search) this.#search.addEventListener('input', () => this.#filter());
    this.#list.addEventListener('change', (e) => this.#changed(e));
    this.#form.addEventListener('change', (e) => { if (!this.#multiple && e.target.matches('input[type="radio"]')) this.#form.requestSubmit(); });
    if (!this.#search?.value.trim()) this.#addFolds();            // a page that shows matches is flat: nothing to fold
    this.#count();
  }

  #rows() { return [...this.#list.querySelectorAll('.cp-row[data-id]')]; }
  #nameOf(row) { return row.querySelector('.cp-name > span')?.textContent.toLowerCase() ?? ''; }

  #filter() {
    const q = this.#search.value.trim().toLowerCase();
    const rows = this.#rows();
    const names = new Map(rows.map((r) => [r.dataset.id, this.#nameOf(r)]));
    let shown = 0;
    for (const row of rows) {
      const own = this.#nameOf(row), parent = row.dataset.parent ? names.get(row.dataset.parent) ?? '' : '';
      const childHit = !row.dataset.parent && rows.some((c) => c.dataset.parent === row.dataset.id && this.#nameOf(c).includes(q));
      const show = !q || own.includes(q) || parent.includes(q) || childHit;
      row.hidden = !show;
      if (show) shown++;
    }
    for (const plain of this.#list.querySelectorAll('.cp-none-row')) plain.hidden = q !== '';
    if (this.#nothing) this.#nothing.hidden = shown > 0;
  }

  #changed(e) {
    const box = e.target;
    if (!this.#multiple || !box.matches('input[type="checkbox"]')) return;
    const row = box.closest('.cp-row');
    if (row && row.classList.contains('root')) {                  // a root ticks its whole subtree
      for (const child of this.#list.querySelectorAll(`.cp-row[data-parent="${CSS.escape(row.dataset.id)}"] input`)) child.checked = box.checked;
    }
    this.#count();
  }

  #count() {
    if (!this.#multiple || !this.#submit) return;
    const n = this.querySelectorAll('.cp-list input[type="checkbox"]:checked').length;
    this.#submit.textContent = word(this, 'doneCount').replace('{n}', String(n));
  }

  #addFolds() {
    for (const root of this.#list.querySelectorAll('.cp-row.root')) {
      const children = [...this.#list.querySelectorAll(`.cp-row[data-parent="${CSS.escape(root.dataset.id)}"]`)];
      if (!children.length) continue;
      const name = this.#nameOf(root);
      const button = h('button', { class: 'btn ghost icon-only cp-fold', type: 'button', 'aria-expanded': 'true', 'aria-label': word(this, 'fold').replace('{name}', name), title: word(this, 'fold').replace('{name}', name) }, icon(this, 'down'));
      button.addEventListener('click', () => {
        const open = button.getAttribute('aria-expanded') !== 'true';
        button.setAttribute('aria-expanded', String(open));
        const label = word(this, open ? 'fold' : 'unfold').replace('{name}', name);
        button.setAttribute('aria-label', label);
        button.setAttribute('title', label);
        for (const child of children) child.classList.toggle('folded', !open);
      });
      root.append(button);
    }
  }
}

customElements.define('b-picker', BPicker);
