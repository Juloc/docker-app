// <b-checktree>: the boxes of a CheckTree (CODE-06). The box of a row that holds others ticks all under it, and every such box says whether all, some or none under it are ticked; the search narrows the rows. Folding is
// the browser's own details.
import { headState, shown } from './PickMatch.js';

const boxOf = (item) => item.querySelector(':scope > label > input');
const under = (item) => [...item.querySelectorAll(':scope > .ck-fold > .ck-rows > .ck-item')];

class BCheckTree extends HTMLElement {
  connectedCallback() {
    for (const box of this.querySelectorAll('input.ck-part')) { box.classList.remove('ck-part'); box.indeterminate = true; }
    if (this.dataset.wired !== undefined) return;
    this.dataset.wired = '';
    this.addEventListener('change', (e) => this.#changed(e));
    this.addEventListener('input', (e) => { if (e.target.matches('[data-pf-find]')) { e.stopPropagation(); this.#narrow(e.target.value); } });
    this.addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.target.matches('[data-pf-find]')) e.preventDefault(); });      // Enter in the search never sends the form
  }

  #changed(e) {
    const item = e.target.closest('.ck-item');
    if (!item) return;
    if (e.target.parentElement.matches('.ck-all')) for (const box of item.querySelectorAll('.ck-rows input')) if (!(e.target.checked && box.closest('.ck-gone'))) { box.checked = e.target.checked; box.indeterminate = false; }
    for (let one = item; one; one = one.parentElement.closest('.ck-item')) {      // it and what stands over it
      const rows = under(one).filter((r) => !r.classList.contains('ck-gone') || boxOf(r).checked);      // an unticked row that can no longer be chosen does not count
      if (rows.length) Object.assign(boxOf(one), headState(rows.map((r) => ({ checked: boxOf(r).checked, partly: boxOf(r).indeterminate }))));
    }
  }

  #narrow(text) {
    const list = this.querySelector('.ck-list'), q = text.trim();
    list.classList.toggle('finding', q !== '');
    const items = [...list.querySelectorAll('.ck-item')];
    const seen = shown(items.map((i) => ({ name: i.querySelector('.pf-name > span').textContent, parent: items.indexOf(i.parentElement.closest('.ck-item')) })), q);
    items.forEach((item, i) => { item.hidden = !seen[i]; });
    this.querySelector('.pf-nothing').hidden = seen.includes(true);
  }
}

customElements.define('b-checktree', BCheckTree);
