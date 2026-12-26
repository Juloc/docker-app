// <b-dropdown>: the dropdown with search of 0.x over a real <select> (CODE-06). The select stays the value of the form and is changed by this script (and fires input and change), so the page
// works without it. The server writes the button in the look of a field over the select (this script only wires it); its list is a sheet from below on a phone and hangs at the button on a wide screen. Keyboard: arrows, Page keys, Home and End,
// Enter, Escape, type-ahead; the list has the roles listbox, group and option. An option may carry data-sub (a second line) and data-badge (a quiet tag); an optgroup becomes a group with a header
// that is no entry (the keys skip it, search hides it when nothing of the group is left). A select with the attribute multiple is the multi-choice: every entry has a check box, a choice toggles it and the list
// stays open (Escape or a press outside closes it); the field says "any", the chosen names, "first +n" when they are long, or "n chosen" (in a filter bar: see #paintWords). The words (search, nothing found, any, chosen) come from data- attributes written by the server.
import { fold, h, icon, nextId, onlyCloses, word } from './dom.js';
import { fitNames } from './FitNames.js';

const isWide = () => matchMedia('(min-width: 600px)').matches;
const NAMES_FIT = 18;

class BDropdown extends HTMLElement {
  #select = null;
  #button = null;
  #valueEl = null;
  #id = '';
  #ui = null;          // the open list and what belongs to it, or null
  #items = [];
  #active = -1;
  #typed = '';
  #typedAt = 0;

  // the button and its words are written by the server (FormSelect); here they are only wired, and nothing on the page changes. The button takes over the select's id, so the label of the field names it
  connectedCallback() {
    if (this.#button) return;
    const select = this.querySelector('select'), button = this.querySelector('.dd-button');
    if (!select || !button) return;
    this.#select = select;
    this.#button = button;
    this.#valueEl = button.querySelector('.dd-value');
    this.#id = select.id || nextId('dd');
    button.id = this.#id;
    for (const [name, value] of [['role', 'combobox'], ['aria-haspopup', 'listbox'], ['aria-expanded', 'false'], ['aria-controls', this.#id + '-list']]) button.setAttribute(name, value);
    select.removeAttribute('id');
    button.addEventListener('keydown', (e) => this.#onKey(e));
    button.addEventListener('click', () => (this.#ui ? this.#close(true) : this.#show()));
    select.addEventListener('change', () => this.#paint());
    this.#paint();                              // the same words as the server's; a browser that restored the form gets them right
    if (select.autofocus) button.focus();
  }

  disconnectedCallback() { this.#close(false); }

  get #useSearch() { return this.hasAttribute('data-search'); }

  #options() { return [...this.#select.options].filter((o) => !o.disabled); }

  #sub(option) { return option.dataset.sub || ''; }

  get #multi() { return this.#select.multiple; }

  // the same rule as FormSelect.ChosenText: the names joined while they are short, else "first +n", else "n chosen" (no measuring, so the server writes the same)
  #chosenText(names) {
    if (!names.length) return word(this, 'any');
    const joined = names.join(', ');
    if (names.length === 1 || joined.length <= NAMES_FIT) return joined;
    const first = names[0] + ' +' + (names.length - 1);
    return first.length <= NAMES_FIT ? first : word(this, 'chosen').replace('{n}', String(names.length));
  }

  // a filter of a FilterBar (data-fit): the names that fit ("Mia, Ben, +3") or the field's name while nothing is chosen; the title and what a screen reader hears always name the field. The same as FormSelect writes it
  #paintWords() {
    const select = this.#select, label = this.dataset.label;
    let options = [...select.selectedOptions];
    if (this.#multi) options = options.sort((a, b) => a.dataset.n - b.dataset.n);
    else if (select.value === this.dataset.neutral) options = [];
    const names = options.map((o) => o.textContent);
    const [head, tail] = names.length ? fitNames(names, Number(this.dataset.fit)) : [label, ''];
    this.#valueEl.replaceChildren(h('span', { class: 'dd-v', text: head }), ...(tail ? [h('span', { class: 'dd-n', text: tail })] : []));
    this.#valueEl.classList.remove('two');
    this.#valueEl.classList.toggle('none', !names.length);
    const full = names.length ? label + ': ' + names.join(', ') : label;
    for (const name of ['title', 'aria-label']) this.#button.setAttribute(name, full);
  }

  #paint() {
    if (this.dataset.fit) { this.#paintWords(); return; }
    if (this.#multi) {
      const names = [...this.#select.selectedOptions].map((o) => o.textContent);
      this.#fill(this.#chosenText(names));
      this.#valueEl.classList.remove('two');
      this.#valueEl.classList.toggle('none', !names.length);
      this.#button.title = names.length > 1 ? names.join(', ') : '';
      return;
    }
    const chosen = this.#select.selectedOptions[0];
    const sub = chosen ? this.#sub(chosen) : '';
    this.#fill(chosen ? chosen.textContent : '');
    if (sub) this.#valueEl.append(h('span', { class: 'dd-sub', text: sub }));
    this.#valueEl.classList.toggle('two', !!sub);
    this.#valueEl.classList.toggle('none', !chosen);
  }

  // the value, with the field's name before it when the page says so ("State: All"; the label element stays for a screen reader)
  #fill(text) {
    const prefix = this.dataset.prefix;
    this.#valueEl.replaceChildren(...(prefix ? [h('span', { class: 'dd-prefix', text: prefix + ': ' }), h('span', { class: 'dd-v', text })] : [text]));
  }

  #visible() { return this.#items.filter((i) => !i.el.hidden); }

  #setActive(item, scroll = true) {
    this.#active = item ? this.#items.indexOf(item) : -1;
    for (const i of this.#items) i.el.classList.toggle('active', i === item);
    const focusEl = this.#ui.search || this.#button;
    if (item) { focusEl.setAttribute('aria-activedescendant', item.el.id); if (scroll) item.el.scrollIntoView({ block: 'nearest' }); }
    else focusEl.removeAttribute('aria-activedescendant');
  }

  #filter() {
    const q = this.#ui.search ? fold(this.#ui.search.value.trim()) : '';
    for (const i of this.#items) i.el.hidden = !!q && !fold(i.label + ' ' + i.sub).includes(q);
    for (const g of this.#ui.groups) g.el.hidden = g.items.every((i) => i.el.hidden);
    const shown = this.#visible();
    this.#ui.none.hidden = shown.length > 0;
    this.#setActive(shown.find((i) => i.value === this.#select.value && !q) || shown[0] || null);
  }

  #place() {
    if (!this.#ui) return;
    const list = this.#ui.list;
    if (!isWide()) {                                              // the sheet: the stylesheet places it; keep it above the keyboard
      const vv = window.visualViewport;
      list.style.maxHeight = vv ? Math.round(vv.height * 0.72) + 'px' : '';
      list.style.bottom = vv ? Math.max(0, innerHeight - vv.height - vv.offsetTop) + 'px' : '';
      return;
    }
    const r = this.#button.getBoundingClientRect(), gap = 8, margin = 8;
    const width = Math.min(Math.max(r.width, this.#useSearch ? 280 : 200), innerWidth - margin * 2);
    list.style.width = width + 'px';
    list.style.left = Math.max(margin, Math.min(r.left, innerWidth - width - margin)) + 'px';
    list.style.maxHeight = ''; list.style.top = '0'; list.style.bottom = '';
    const natural = Math.min(list.offsetHeight, 360), below = innerHeight - r.bottom - gap - margin, above = r.top - gap - margin;
    if (natural <= below || below >= above) { list.style.top = r.bottom + gap + 'px'; list.style.maxHeight = Math.max(120, Math.min(360, below)) + 'px'; }
    else { list.style.top = 'auto'; list.style.bottom = innerHeight - r.top + gap + 'px'; list.style.maxHeight = Math.max(120, Math.min(360, above)) + 'px'; }
  }

  #toggle(item) {                                                 // the multi-choice: the entry changes, the list stays
    const option = [...this.#select.options].find((o) => o.value === item.value);
    if (!option) return;
    option.selected = !option.selected;
    item.el.setAttribute('aria-selected', String(option.selected));
    this.#paint();
    this.#select.dispatchEvent(new Event('input', { bubbles: true }));
    this.#select.dispatchEvent(new Event('change', { bubbles: true }));
  }

  #choose(item) {
    if (!item) return;
    if (this.#multi) { this.#toggle(item); return; }
    this.#close(true);
    if (item.value === this.#select.value) return;
    this.#select.value = item.value;
    this.#select.dispatchEvent(new Event('input', { bubbles: true }));
    this.#select.dispatchEvent(new Event('change', { bubbles: true }));
  }

  #close(refocus) {
    if (!this.#ui) return;
    const { list, scrim, off } = this.#ui;
    this.#ui = null; this.#active = -1; this.#typed = '';
    list.remove(); if (scrim) scrim.remove(); off();
    this.classList.remove('open');
    this.#button.setAttribute('aria-expanded', 'false');
    this.#button.removeAttribute('aria-activedescendant');
    if (refocus) this.#button.focus();
  }

  #move(delta) {
    const shown = this.#visible();
    if (!shown.length) return;
    const at = shown.indexOf(this.#items[this.#active]);
    this.#setActive(shown[at < 0 ? (delta > 0 ? 0 : shown.length - 1) : Math.min(shown.length - 1, Math.max(0, at + delta))]);
  }

  #jump(text) {                                                   // type-ahead: the next entry that starts with what was typed
    const now = Date.now();
    this.#typed = now - this.#typedAt > 700 ? text : this.#typed + text;
    this.#typedAt = now;
    const shown = this.#visible(), from = Math.max(0, shown.indexOf(this.#items[this.#active]));
    const skip = this.#typed.length === 1 ? 1 : 0;
    const order = [...shown.slice(from + skip), ...shown.slice(0, from + skip)];
    this.#setActive(order.find((i) => fold(i.label).startsWith(fold(this.#typed))) || this.#items[this.#active] || null);
  }

  #onKey(e) {
    const isOpen = !!this.#ui, printable = e.key.length === 1 && !e.ctrlKey && !e.metaKey && !e.altKey;
    if (!isOpen) {
      if (['ArrowDown', 'ArrowUp', 'Enter', ' ', 'Home', 'End'].includes(e.key) || printable) { e.preventDefault(); this.#show(printable && e.key !== ' ' ? e.key : ''); }
      return;
    }
    switch (e.key) {
      case 'ArrowDown': e.preventDefault(); this.#move(1); break;
      case 'ArrowUp': e.preventDefault(); this.#move(-1); break;
      case 'PageDown': e.preventDefault(); this.#move(8); break;
      case 'PageUp': e.preventDefault(); this.#move(-8); break;
      case 'Home': case 'End':
        if (this.#ui.search && !e.ctrlKey) break;                  // in the search field they move the caret; with Ctrl they move in the list
        e.preventDefault();
        { const shown = this.#visible(); this.#setActive(e.key === 'Home' ? shown[0] : shown[shown.length - 1]); }
        break;
      case 'Enter': e.preventDefault(); this.#choose(this.#items[this.#active]); break;
      case 'Escape': e.preventDefault(); e.stopPropagation(); this.#close(true); break;
      case 'Tab': this.#close(false); break;
      case ' ': if (!this.#ui.search) { e.preventDefault(); this.#choose(this.#items[this.#active]); } break;
      default:
        if (printable && !this.#ui.search) { e.preventDefault(); this.#jump(e.key); }
        else if (printable && e.target !== this.#ui.search) this.#ui.search.focus();      // opened by touch, then a keyboard: the letter lands in the field
    }
  }

  #show(first = '') {
    if (this.#ui || this.#button.disabled) return;
    const phone = !isWide(), id = this.#id, listId = id + '-list';
    const label = document.querySelector(`label[for="${CSS.escape(id)}"]`)?.textContent || '';
    const searchEl = this.#useSearch
      ? h('input', { class: 'dd-input', type: 'text', role: 'combobox', 'aria-autocomplete': 'list', 'aria-expanded': 'true', 'aria-controls': listId, 'aria-label': word(this, 'searchLabel'), placeholder: word(this, 'searchLabel'), autocomplete: 'off', spellcheck: 'false' })
      : null;
    const made = new Map();
    this.#items = this.#options().map((option, n) => {
      const multi = this.#multi, selected = multi ? option.selected : option.value === this.#select.value, sub = this.#sub(option), badge = option.dataset.badge || '';
      const el = h('div', { class: 'dd-option' + (sub ? ' two' : ''), role: 'option', id: `${id}-o${n}`, 'aria-selected': String(selected) },
        multi ? h('span', { class: 'dd-box' }, icon(this, 'check')) : null,
        h('span', { class: 'dd-text' }, h('span', { class: 'dd-label', text: option.textContent }), sub ? h('span', { class: 'dd-sub', text: sub }) : null),
        badge ? h('span', { class: 'badge dd-badge', text: badge }) : null, selected && !multi ? icon(this, 'check') : null);
      if (option.dataset.icon) el.querySelector('.dd-text').before(icon(this, option.dataset.icon));
      const item = { value: option.value, label: option.textContent, sub, el };
      made.set(option, item);
      return item;
    });
    // the children of the list: options, and an optgroup as a group with its header (the header is no entry, so the keys never reach it)
    const groups = [], children = [];
    for (const child of this.#select.children) {
      if (child.tagName === 'OPTGROUP') {
        const items = [...child.children].map((o) => made.get(o)).filter(Boolean);
        if (!items.length) continue;
        const name = child.label || '';
        const el = h('div', { class: 'dd-group', role: 'group', 'aria-label': name }, h('div', { class: 'dd-head', 'aria-hidden': 'true', text: name }), items.map((i) => i.el));
        groups.push({ el, items }); children.push(el);
      } else if (made.has(child)) children.push(made.get(child).el);
    }
    const none = h('div', { class: 'dd-none', text: word(this, 'nothing'), hidden: true });
    const optionsEl = h('div', { class: 'dd-options', role: 'listbox', id: listId, 'aria-label': label, 'aria-multiselectable': this.#multi ? 'true' : null }, children, none);
    const list = h('div', { class: 'dd-list' + (this.#multi ? ' dd-multi' : '') }, phone ? h('div', { class: 'dd-title', text: label }) : null,
      searchEl ? h('div', { class: 'dd-search' }, icon(this, 'search'), searchEl) : null, optionsEl);
    const scrim = phone ? h('div', { class: 'dd-scrim' }) : null;
    // the focus stays where it is (the button, or the search field); the mouse must not take it away
    list.addEventListener('mousedown', (e) => { if (!e.target.closest('.dd-search')) e.preventDefault(); });
    optionsEl.addEventListener('click', (e) => { const el = e.target.closest('.dd-option'); this.#choose(this.#items.find((i) => i.el === el)); });
    optionsEl.addEventListener('pointermove', (e) => { const el = e.target.closest('.dd-option'), item = this.#items.find((i) => i.el === el); if (item && item !== this.#items[this.#active]) this.#setActive(item, false); });
    // on a phone the ground behind the list takes the whole press: gone at pointerdown, the click would fall on what lies under it (the filter sheet's own ground, which closes it and with it the choice just made)
    const outside = (e) => { if (e.target !== scrim && !list.contains(e.target) && !this.#button.contains(e.target)) { this.#close(false); onlyCloses(e, this.closest('.fb-form, .fb-stack')); } };
    scrim?.addEventListener('click', () => this.#close(false));
    const reposition = (e) => { if (!(e?.target instanceof Node && list.contains(e.target))) this.#place(); };      // a resize comes from the window, which is no node
    document.addEventListener('pointerdown', outside, true);
    addEventListener('resize', reposition); addEventListener('scroll', reposition, true);
    if (window.visualViewport) window.visualViewport.addEventListener('resize', reposition);
    const off = () => {
      document.removeEventListener('pointerdown', outside, true);
      removeEventListener('resize', reposition); removeEventListener('scroll', reposition, true);
      if (window.visualViewport) window.visualViewport.removeEventListener('resize', reposition);
    };
    this.#ui = { list, scrim, search: searchEl, none, groups, off };
    if (searchEl) { searchEl.addEventListener('keydown', (e) => this.#onKey(e)); searchEl.addEventListener('input', () => this.#filter()); }
    // the list lives in the top layer (a popover), inside the dialog when the field stands in one (a modal dialog makes everything outside it inert); without popover support it is a fixed box
    for (const el of [scrim, list]) if (el && el.showPopover) el.setAttribute('popover', 'manual');
    (this.closest('dialog') || document.body).append(...(scrim ? [scrim] : []), list);
    for (const el of [scrim, list]) if (el && el.showPopover) el.showPopover();
    this.classList.add('open');
    this.#button.setAttribute('aria-expanded', 'true');
    this.#place();
    // with a finger the search field waits for a tap: focused at once, the keyboard opened over half the sheet and hid the list (seen live, 15 Dec 2026, decisions 765 and 1062);
    // a key typed on the button (a hardware keyboard) still goes to the search
    if (searchEl && (first || !matchMedia('(pointer: coarse)').matches)) { searchEl.focus(); if (first) searchEl.value = first; }
    this.#filter();
    // the list keeps the height it opened with, all entries in it: nothing jumps while typing or when nothing is found (its largest height still clamps it)
    if (searchEl) { const typed = searchEl.value; searchEl.value = ''; this.#filter(); list.style.height = list.offsetHeight + 'px'; searchEl.value = typed; this.#filter(); }
    if (first && !searchEl) this.#jump(first);
  }
}

customElements.define('b-dropdown', BDropdown);
