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
    fitPill(this);
  }
}

// A floating bar of keys in one line (the wide dock and the pill of chosen rows). Every key has its word (decision 1015: an icon without its word only where the action asked for it). When the line is wider than
// the content, the keys that may move go into the "⋮" one by one from the end (the delete key last of all; the main action never), and the "⋮" shows only while it holds something. Without script every key stays.
// <box> is the plate that must not get wider than the room, <bar> holds the keys and the "⋮" <more> with its <menu>, <movable> are the keys that may move.
const fitKeys = ({ box, bar, more, menu, movable }) => {
  for (const k of menu?.querySelectorAll(':scope > [data-moved]') ?? []) { k.removeAttribute('data-moved'); k.className = k.dataset.was; delete k.dataset.was; if (k.dataset.tip) { k.title = k.dataset.tip; delete k.dataset.tip; } bar.insertBefore(k, more); }   // start again from the full bar
  const gone = (c) => c.classList.contains('below-1280') && getComputedStyle(c).display === 'none';      // LinkButton.Below: it takes no room and fills no menu
  const holds = () => !!menu && [...menu.children].some((c) => !c.classList.contains('menu-label') && !gone(c));
  const sync = () => { if (more) more.hidden = !holds(); };
  // a dock in the content has its column for room
  const under = box.classList.contains('under');
  const main = under ? box.parentElement : document.querySelector('.shell-main'), max = parseFloat(getComputedStyle(box).maxWidth) || Infinity;
  const room = Math.min(max, (main ? main.clientWidth : innerWidth) - (under ? 0 : 48));
  const over = () => box.scrollWidth > room + 1;
  sync();
  let k;
  const rest = movable();
  while (menu && over() && (k = rest.pop())) {
    const del = k.classList.contains('bar-del');     // the delete key stands at the end of the menu
    // a job's key keeps its classes: the menu styles it where it stands (JobKey.css), and its answers rewrite them
    if (gone(k)) continue;
    k.dataset.was = k.className; if (!k.matches('b-jobkey')) k.className = (del || k.classList.contains('dgo') ? 'menu-item danger' : 'menu-item') + (k.classList.contains('below-1280') ? ' below-1280' : ''); k.setAttribute('data-moved', '');     // in the menu a key is a line of the menu, with the classes it had kept for the way back
    const first = menu.querySelector('.menu-label')?.nextSibling ?? menu.firstChild;
    menu.insertBefore(k, del ? null : first); sync();
  }
  for (const a of menu?.querySelectorAll('[data-moved] > .act-label') ?? []) { const btn = a.parentElement; if (btn.title === a.textContent) { btn.dataset.tip = btn.title; btn.removeAttribute('title'); } }
};
// The wide dock (.actions-dock, owner 20 Dec): the main action, then the other actions as keys with icon and name, then the "⋮" with the rest.
const fitDock = (dock) => {
  const bar = dock.querySelector('.dock-acts');
  if (!bar || dock.classList.contains('selecting')) return;      // while rows are chosen the pill of the selection stands here (fitPill)
  fitKeys({ box: dock, bar, more: bar.querySelector('.page-more-btn'), menu: bar.querySelector('.menu.act-menu'), movable: () => [...bar.children].filter((c) => c.matches('.btn.top-act:not(.top-main), b-jobkey.jk-bar:not(.top-main)')).sort((a, b) => b.classList.contains('bar-del') - a.classList.contains('bar-del')) });
};
// The pill of chosen rows on a computer (decision 977): the count, the keys, the "⋮", the red keys and the cross; the red ones, the count and the cross never move.
const fitPill = (pill) => {
  if (pill.hidden) { const dock = pill.closest('.actions-dock'); if (dock) fitDock(dock); return; }
  const box = pill.closest('.action-pill');
  if (!box || !matchMedia('(min-width: 900px)').matches) return;
  fitKeys({ box, bar: pill, more: pill.querySelector(':scope > .page-more-btn'), menu: pill.querySelector(':scope > .menu'), movable: () => [...pill.children].filter((c) => c.matches('.btn:not(.pill-sel-clear, .page-more-btn, .dgo)')) });
};
customElements.define('b-pillsel', BPillSel);      // here and not above: a pill in the page is set up at once, and that fits its keys
const fitDocks = () => { document.querySelectorAll('.actions-dock').forEach(fitDock); document.querySelectorAll('b-pillsel:not(.top-sel)').forEach(fitPill); };
addEventListener('resize', fitDocks);       // once; a page without a bar has nothing to fit
let watched = null;                         // the observer of the page's content area: a new page has a new one
onPage(() => {
  watched?.disconnect();
  if (!document.querySelector('.actions-dock, b-pillsel:not(.top-sel)')) return;
  fitDocks();
  document.fonts?.ready.then(fitDocks);
  const main = document.querySelector('.shell-main');
  if (main && 'ResizeObserver' in window) {
    watched = new ResizeObserver(fitDocks);
    watched.observe(main);
    for (const dock of document.querySelectorAll('.actions-dock.under')) watched.observe(dock.parentElement);      // a column is dragged without the content changing its width
  }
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
