// <b-zonechoice>: the time zone picker over the select the server wrote (decision 985). The select stays the field that is posted; this script draws a searchable list from its options (flag, city, offset, the time there), under the field on a
// computer and as a sheet from below on a phone. Without it the select is shown as it is. No word of a person lives here: the labels come from the server (data-*), the names of countries for the search from the browser (Intl.DisplayNames).
const SVG = 'http://www.w3.org/2000/svg';
const fold = (s) => s.normalize('NFD').replace(/\p{M}/gu, '').replace(/_/g, ' ').toLocaleLowerCase();
const offset = (m) => (m === 0 ? 'UTC±0' : `UTC${m < 0 ? '−' : '+'}${Math.trunc(Math.abs(m) / 60)}${m % 60 ? ':' + String(Math.abs(m % 60)).padStart(2, '0') : ''}`);
const clock = (m) => new Date(Date.now() + m * 60000).toISOString().slice(11, 16);
const el = (tag, props = {}, ...children) => {
  const node = document.createElement(tag);
  for (const [k, v] of Object.entries(props)) if (k === 'text') node.textContent = v; else node.setAttribute(k, v);
  node.append(...children.filter(Boolean));
  return node;
};

let made = 0;

class BZoneChoice extends HTMLElement {
  #pop = null;
  #scrim = null;
  #active = 0;
  #rows = [];
  #id = `zc${++made}`;
  #countries = null;

  connectedCallback() {
    this.select = this.querySelector('select');
    this.field = this.querySelector('.zfield');
    if (!this.select || !this.field || typeof this.showPopover !== 'function') return;
    this.field.addEventListener('click', this.#toggle);
    this.field.addEventListener('keydown', this.#fieldKey);
    this.select.addEventListener('change', this.#paint);
    this.select.addEventListener('focus', this.#toField);       // a press on the label goes to the field that is seen
    // a choice made before this element started (the detected zone of the welcome step, a form the browser filled again): the field follows it
    if (this.select.selectedOptions[0] && !this.select.selectedOptions[0].defaultSelected) this.#paint();
  }

  disconnectedCallback() {
    this.#close(false);
    this.field?.removeEventListener('click', this.#toggle);
    this.field?.removeEventListener('keydown', this.#fieldKey);
    this.select?.removeEventListener('change', this.#paint);
    this.select?.removeEventListener('focus', this.#toField);
  }

  #toField = () => this.field.focus();

  #icon(name, cls = 'icon') {
    const svg = document.createElementNS(SVG, 'svg');
    svg.setAttribute('class', cls);
    svg.setAttribute('aria-hidden', 'true');
    svg.setAttribute('focusable', 'false');
    const use = document.createElementNS(SVG, 'use');
    use.setAttribute('href', `${this.dataset.icons}#${name}`);
    svg.append(use);
    return svg;
  }

  // what a row and the field show of one option
  #parts(option) {
    const asDevice = option.value === 'device';
    const city = asDevice ? option.textContent : option.textContent.replace(/ \(UTC[^)]*\)$/, '');
    const minutes = option.dataset.o === undefined ? null : Number(option.dataset.o);
    const flag = el('span', { class: `zflag ${option.dataset.c ? 'zf-' + option.dataset.c : 'zf-none'}`, 'aria-hidden': 'true' }, option.dataset.c ? null : this.#icon('globe'));
    const under = minutes === null ? '' : (option.dataset.d ? `${option.dataset.d} · ` : '') + offset(minutes);
    return [flag, el('span', { class: 'znm' }, el('b', { text: city }), under ? el('span', { text: under }) : null), minutes === null ? null : el('span', { class: 'zclk', text: clock(minutes) })];
  }

  // the field follows the select (a choice here, or another script that sets the detected zone)
  #paint = () => {
    const option = this.select.selectedOptions[0];
    if (option) this.field.querySelector('.zval').replaceChildren(...this.#parts(option).filter(Boolean));
  };

  #countryName(code) {
    if (!code) return '';
    try {
      this.#countries ??= new Intl.DisplayNames([document.documentElement.lang || 'en'], { type: 'region' });
      return this.#countries.of(code.toUpperCase()) ?? '';
    } catch { return ''; }
  }

  // every option once, in its group; without a row "as this device" the zone the browser is in stands in the first group
  #groups() {
    const groups = [...this.select.querySelectorAll('optgroup')].map((g) => ({ label: g.label, options: [...g.children] }));
    if (!groups.length) return [{ label: this.dataset.device, options: [...this.select.options] }];
    if (!this.select.querySelector('option[value="device"]')) {
      let own = '';
      try { own = Intl.DateTimeFormat().resolvedOptions().timeZone || ''; } catch { /* the list has every zone anyway */ }
      const mine = [...this.select.options].find((o) => o.value === own);
      if (mine) {
        for (const g of groups) g.options = g.options.filter((o) => o !== mine);
        groups[0].options.unshift(mine);
      }
    }
    // a zone added to the select by another script stands with the device
    for (const o of this.select.children) if (o.tagName === 'OPTION' && !groups.some((g) => g.options.includes(o))) groups[0].options.push(o);
    return groups;
  }

  #list(text) {
    const wanted = fold(text.trim());
    const hit = (o) => !wanted || fold(`${o.textContent} ${o.value} ${o.dataset.d ?? ''} ${this.#countryName(o.dataset.c)}`).includes(wanted);
    const list = this.#pop.querySelector('.zlist');
    this.#rows = [];
    const nodes = [];
    for (const group of this.#groups()) {
      const options = group.options.filter(hit);
      if (!options.length) continue;
      const box = el('div', { role: 'group', 'aria-label': group.label }, el('span', { class: 'zh', 'aria-hidden': 'true', text: group.label }));
      for (const o of options) {
        const row = el('div', { class: 'zrow opt', role: 'option', id: `${this.#id}-o${this.#rows.length}`, 'aria-selected': String(o.selected) }, ...this.#parts(o));
        this.#rows.push({ row, option: o });
        box.append(row);
      }
      nodes.push(box);
    }
    list.replaceChildren(...(nodes.length ? nodes : [el('p', { class: 'znone', text: this.dataset.nothing })]));
    this.#mark(wanted ? 0 : Math.max(0, this.#rows.findIndex((r) => r.option.selected)), true);
  }

  #mark(i, scroll) {
    const input = this.#pop.querySelector('input');
    const n = this.#rows.length;
    if (!n) { input.removeAttribute('aria-activedescendant'); return; }
    this.#rows[this.#active]?.row.classList.remove('act');
    this.#active = (i + n) % n;
    const row = this.#rows[this.#active].row;
    row.classList.add('act');
    input.setAttribute('aria-activedescendant', row.id);
    if (!scroll) return;
    const list = this.#pop.querySelector('.zlist');
    const top = row.getBoundingClientRect().top - list.getBoundingClientRect().top + list.scrollTop;
    if (top < list.scrollTop + 30) list.scrollTop = top - 30;
    else if (top + row.offsetHeight > list.scrollTop + list.clientHeight) list.scrollTop = top + row.offsetHeight - list.clientHeight + 6;
  }

  #place = () => {
    if (!this.#pop || this.#pop.classList.contains('as-sheet')) return;
    const r = this.field.getBoundingClientRect();
    this.#pop.style.left = `${r.left + scrollX}px`;
    this.#pop.style.top = `${r.bottom + scrollY + 8}px`;
    this.#pop.style.width = `${r.width}px`;
  };

  #open() {
    const sheet = matchMedia('(max-width: 600px)').matches;
    const input = el('input', { type: 'text', role: 'combobox', 'aria-expanded': 'true', 'aria-controls': `${this.#id}-list`, 'aria-label': this.dataset.search, placeholder: this.dataset.placeholder, autocomplete: 'off', spellcheck: 'false' });
    const list = el('div', { class: 'zlist', id: `${this.#id}-list`, role: 'listbox', 'aria-label': this.dataset.list, tabindex: '-1' });
    this.#pop = el('div', { class: `zpop${sheet ? ' as-sheet' : ''}`, popover: 'manual' }, el('span', { class: 'zgrip' }), el('div', { class: 'zsearch' }, this.#icon('search'), input), list);
    if (sheet) {
      this.#scrim = el('div', { class: 'zscrim', popover: 'manual' });
      // the scrim closes on the click, not on the press: otherwise the same tap would press what lies under it
      this.#scrim.addEventListener('click', () => this.#close(false));
      this.append(this.#scrim);
      this.#scrim.showPopover();
    }
    this.append(this.#pop);
    this.#pop.showPopover();
    this.#pop.addEventListener('input', (e) => { e.stopPropagation(); this.#list(input.value); });       // typing a search is not a change of the form
    this.#pop.addEventListener('change', (e) => e.stopPropagation());
    this.#pop.addEventListener('keydown', this.#key);
    this.#pop.addEventListener('click', (e) => { const hit = this.#rows.find((r) => r.row.contains(e.target)); if (hit) this.#choose(hit.option); });
    this.#pop.addEventListener('pointermove', (e) => { if (e.pointerType !== 'mouse') return; const i = this.#rows.findIndex((r) => r.row.contains(e.target)); if (i >= 0 && i !== this.#active) this.#mark(i, false); });
    this.field.setAttribute('aria-expanded', 'true');
    this.#place();
    this.#list('');
    // no keyboard over the sheet on a touch screen until the person taps the search
    (matchMedia('(pointer: coarse)').matches ? list : input).focus({ preventScroll: true });
    if (!sheet) { const b = this.#pop.getBoundingClientRect(); if (b.bottom > innerHeight) scrollBy(0, Math.min(b.bottom - innerHeight + 8, b.top - 90)); }
    addEventListener('resize', this.#place);
    addEventListener('scroll', this.#place, true);
    addEventListener('pointerdown', this.#outside);
  }

  #close(back = true) {
    if (!this.#pop) return;
    removeEventListener('resize', this.#place);
    removeEventListener('scroll', this.#place, true);
    removeEventListener('pointerdown', this.#outside);
    this.#pop.remove();
    this.#scrim?.remove();
    this.#pop = this.#scrim = null;
    this.#rows = [];
    this.field.setAttribute('aria-expanded', 'false');
    if (back) this.field.focus({ preventScroll: true });
  }

  #choose(option) {
    const changed = !option.selected;
    option.selected = true;
    this.#close();
    if (changed) {
      this.select.dispatchEvent(new Event('input', { bubbles: true }));
      this.select.dispatchEvent(new Event('change', { bubbles: true }));
    }
  }

  #toggle = () => (this.#pop ? this.#close() : this.#open());

  #fieldKey = (e) => {
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { e.preventDefault(); if (!this.#pop) this.#open(); }
  };

  #outside = (e) => { if (e.target !== this.#scrim && !this.#pop.contains(e.target) && !this.field.contains(e.target)) this.#close(false); };

  #key = (e) => {
    const k = e.key;
    if (k === 'ArrowDown' || k === 'ArrowUp') { e.preventDefault(); this.#mark(this.#active + (k === 'ArrowDown' ? 1 : -1), true); }
    else if (k === 'PageDown' || k === 'PageUp') { e.preventDefault(); this.#mark(Math.max(0, Math.min(this.#rows.length - 1, this.#active + (k === 'PageDown' ? 5 : -5))), true); }
    else if (k === 'Enter') { e.preventDefault(); const hit = this.#rows[this.#active]; if (hit) this.#choose(hit.option); }
    else if (k === 'Escape' || k === 'Tab') { e.preventDefault(); e.stopPropagation(); this.#close(); }       // a dialog around it stays
  };
}

customElements.define('b-zonechoice', BZoneChoice);
