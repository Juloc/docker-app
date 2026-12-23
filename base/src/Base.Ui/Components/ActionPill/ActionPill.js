// <b-pillsel>: the selection state of an action pill (decision 422, CODE-06). It stays hidden until a check box of its form is ticked, then shows "N selected", the bulk actions and a button that clears the choice,
// and hides the rest of the pill. Without this script the pill keeps its own actions and the bulk buttons stay in the form (PAGE-01). The check boxes are the ones that belong to the form (inside it, or naming it with form="id"); one with data-all is no row.
import { onPage } from './dom.js';
class BPillSel extends HTMLElement {
  #form = null;
  #onChange = (e) => { if (e.target instanceof HTMLInputElement && e.target.type === 'checkbox' && e.target.form === this.#form) this.#update(); };
  #onSel = () => this.#update();
  #onClear = () => {
    // a 'change' per box: the table (rows marked) listens to it, and so does this pill
    for (const box of this.#boxes(true)) if (box.checked) { box.checked = false; box.dispatchEvent(new Event('change', { bubbles: true })); }
    this.#update();
  };

  connectedCallback() {
    this.#form = document.getElementById(this.dataset.selectForm);
    if (!this.#form) return;
    document.addEventListener('change', this.#onChange);
    document.addEventListener('b-selection', this.#onSel);
    this.querySelector('.pill-sel-clear')?.addEventListener('click', this.#onClear);
    this.#update();
  }

  disconnectedCallback() {
    document.removeEventListener('change', this.#onChange);
    document.removeEventListener('b-selection', this.#onSel);
    this.querySelector('.pill-sel-clear')?.removeEventListener('click', this.#onClear);
  }

  #boxes(all = false) {
    return [...document.querySelectorAll('input[type="checkbox"]')].filter((box) => box.form === this.#form && (all || !box.hasAttribute('data-all')));
  }

  #update() {
    const n = this.#boxes().filter((box) => box.checked).length;
    this.querySelector('.pill-sel-n').textContent = String(n);
    this.hidden = n === 0;
    this.closest('.action-pill')?.classList.toggle('selecting', n > 0);
    // in the top bar (decision of 2026-12-14) the bar turns into the selection bar: the stylesheet hides what else the head holds
    this.closest('.shell-head')?.classList.toggle('sel-on', n > 0);
  }
}

customElements.define('b-pillsel', BPillSel);

// The wide dock (.actions-dock, owner 20 Dec): the main action, then the other actions as keys with icon and name, then the "⋮" with the rest. Room shrinks in steps: 1) all keys with names; 2) icons only (.short; the names stay as
// tooltips and for a screen reader); 3) still too wide: the last keys move into the "⋮" one by one (it shows only while it holds something). Without script every key stays. Measured again whenever the content area changes its width.
const fitDock = (dock) => {
  const bar = dock.querySelector('.dock-acts'), more = bar?.querySelector('.page-more-btn'), menu = dock.querySelector('.menu.act-menu');
  if (!bar) return;
  for (const k of dock.querySelectorAll('.menu.act-menu > [data-moved]')) { k.removeAttribute('data-moved'); k.className = k.dataset.was; delete k.dataset.was; bar.insertBefore(k, more); }   // start again from the full bar
  const holds = () => !!menu && [...menu.children].some((c) => !c.classList.contains('menu-label'));
  const sync = () => { if (more) more.hidden = !holds(); };
  const main = document.querySelector('.shell-main'), max = parseFloat(getComputedStyle(dock).maxWidth) || Infinity;
  const room = Math.min(max, (main ? main.clientWidth : innerWidth) - 48);
  const over = () => dock.scrollWidth > room + 1;
  const keys = () => [...bar.children].filter((c) => c.matches('.btn.top-act:not(.top-main)'));
  dock.classList.remove('short'); sync();
  if (over()) {
    dock.classList.add('short');
    let k;
    while (over() && (k = keys().pop())) {
      k.dataset.was = k.className; k.className = 'menu-item'; k.setAttribute('data-moved', '');     // in the menu a key is a line of the menu, with the classes it had kept for the way back
      const first = menu.querySelector('.menu-label')?.nextSibling ?? menu.firstChild;
      menu.insertBefore(k, first); sync();
    }
  }
  const short = dock.classList.contains('short');
  for (const a of dock.querySelectorAll('.btn.top-act > .act-label')) { const btn = a.parentElement; if (short) btn.title = a.textContent; else if (btn.title === a.textContent) btn.removeAttribute('title'); }
  for (const a of menu?.querySelectorAll('[data-moved] > .act-label') ?? []) { const btn = a.parentElement; if (btn.title === a.textContent) btn.removeAttribute('title'); }
};
const fitDocks = () => document.querySelectorAll('.actions-dock').forEach(fitDock);
addEventListener('resize', fitDocks);       // once; a page without a dock has nothing to fit
let watched = null;                         // the observer of the page's content area: a new page has a new one
onPage(() => {
  watched?.disconnect();
  if (!document.querySelector('.actions-dock')) return;
  fitDocks();
  document.fonts?.ready.then(fitDocks);
  const main = document.querySelector('.shell-main');
  if (main && 'ResizeObserver' in window) (watched = new ResizeObserver(fitDocks)).observe(main);
});

// <b-changed data-select-form="id"> inside an action bar or the top bar's change group (decision 488, UI-12): the bar of Save and Cancel appears only once something in that form has changed. Without this script the bar stays, so the page keeps all its buttons (PAGE-01).
class BChanged extends HTMLElement {
  #form = null;
  #bar = null;
  #show = () => this.#bar.classList.remove('unchanged');

  connectedCallback() {
    this.#form = document.getElementById(this.dataset.selectForm);
    this.#bar = this.closest('.action-bar, .top-change');
    if (!this.#form || !this.#bar) return;
    this.#bar.classList.add('unchanged');
    this.#form.addEventListener('input', this.#show);
    this.#form.addEventListener('change', this.#show);
  }

  disconnectedCallback() {
    this.#form?.removeEventListener('input', this.#show);
    this.#form?.removeEventListener('change', this.#show);
  }
}

customElements.define('b-changed', BChanged);
