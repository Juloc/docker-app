// <b-picker>: what the category picker does with script (CODE-06). The page is a plain form with real radio buttons or check boxes and a plain GET search; this adds, over the same markup:
//  1. the tree narrows as you type (a row stays when its name or its parent's name holds the text; a root stays when a child does), and "No category matches" shows when nothing is left;
//  2. a single choice is finished by choosing (the form is sent as it would be by its button);
//  3. in a choice of several a root's tick ticks its whole subtree, and the button says how many are chosen;
//  4. a root with children can be folded;
//  5. on a computer the cursor is in the search field; arrows walk the rows without choosing, Enter chooses (in a field with no address to ask: the first match).
// The words (fold, unfold, the count) come from data- attributes written by the server; nothing is sent but the page's own form.
import { fold, word } from './dom.js';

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
    if (this.#search) {
      this.#search.addEventListener('input', () => this.#filter());
      this.#search.addEventListener('keydown', (e) => this.#fromSearch(e));
      this.addEventListener('keydown', (e) => this.#onRow(e));
      const at = document.activeElement;      // the cursor is in the field on a computer, unless the person or another part is somewhere already
      if (!matchMedia('(pointer: coarse)').matches && (!at || at.contains(this)) && this.#search.getClientRects().length) this.#search.focus({ preventScroll: true });
    }
    this.#list.addEventListener('change', (e) => this.#changed(e));
    this.#form.addEventListener('change', (e) => { if (!this.#multiple && e.target.matches('input[type="radio"]')) this.#form.requestSubmit(); });
    this.#wireFolds();                                             // the server wrote them (none where the page shows matches: that list is flat)
    this.#count();
  }

  #rows() { return [...this.#list.querySelectorAll('.cp-row[data-id]')]; }
  #nameOf(row) { return row.querySelector('.cp-name > span')?.textContent ?? ''; }

  // the radio buttons or check boxes of the rows one can see, in order
  #inputs() { return [...this.#list.querySelectorAll('.cp-row:not([hidden]) input')].filter((i) => i.closest('.cp-row').getClientRects().length); }

  #pick(input) {                                                  // as a press on it: the change finishes a single choice, ticks a subtree
    if (!input) return;
    if (input.type === 'radio' && input.checked) this.#form.requestSubmit(); else input.click();
  }

  #fromSearch(e) {
    if (e.key === 'ArrowDown') { e.preventDefault(); this.#inputs()[0]?.focus(); return; }
    if (e.key !== 'Enter' || this.#search.form) return;           // with an address to ask, Enter asks the server, as before
    e.preventDefault();                                           // what is typed narrows here; Enter takes the first match
    const first = this.#inputs().find((i) => i.closest('.cp-row[data-id]'));
    if (this.#search.value.trim()) this.#pick(first);
  }

  #onRow(e) {
    if (!e.target.matches('.cp-list input')) return;
    if (e.key === 'Enter') { e.preventDefault(); this.#pick(e.target); return; }
    if (e.key !== 'ArrowDown' && e.key !== 'ArrowUp') return;
    e.preventDefault();                                           // a radio button's own arrows would choose, and a choice ends the picker
    const inputs = this.#inputs(), at = inputs.indexOf(e.target) + (e.key === 'ArrowDown' ? 1 : -1);
    if (at < 0) this.#search.focus(); else inputs[at]?.focus();
  }

  #filter() {
    const q = fold(this.#search.value.trim());
    if (q && !this.#list.style.minHeight) this.#list.style.minHeight = this.#list.offsetHeight + 'px';      // the page keeps its height while typing
    else if (!q) this.#list.style.minHeight = '';
    const recent = this.querySelector('.cp-recent');
    if (recent) recent.hidden = q !== '';
    this.#list.classList.toggle('finding', q !== '');              // a folded child that matches is shown too
    const rows = this.#rows();
    const names = new Map(rows.map((r) => [r.dataset.id, fold(this.#nameOf(r))]));
    let shown = 0;
    for (const row of rows) {
      const own = fold(this.#nameOf(row)), parent = row.dataset.parent ? names.get(row.dataset.parent) ?? '' : '';
      const childHit = !row.dataset.parent && rows.some((c) => c.dataset.parent === row.dataset.id && fold(this.#nameOf(c)).includes(q));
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

  #wireFolds() {
    for (const button of this.#list.querySelectorAll('.cp-fold')) {
      const root = button.closest('.cp-row'), name = this.#nameOf(root).toLowerCase();
      const children = [...this.#list.querySelectorAll(`.cp-row[data-parent="${CSS.escape(root.dataset.id)}"]`)];
      button.setAttribute('aria-expanded', 'true');
      button.setAttribute('title', button.getAttribute('aria-label'));
      button.addEventListener('click', () => {
        const open = button.getAttribute('aria-expanded') !== 'true';
        button.setAttribute('aria-expanded', String(open));
        const label = word(this, open ? 'fold' : 'unfold').replace('{name}', name);
        button.setAttribute('aria-label', label);
        button.setAttribute('title', label);
        for (const child of children) child.classList.toggle('folded', !open);
      });
    }
  }
}

customElements.define('b-picker', BPicker);
