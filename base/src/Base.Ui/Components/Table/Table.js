// <b-table>: what a table of the base does with script (CODE-06). Without it the rows are links and forms and work as they are.
//  1. A click anywhere on a row opens the row's link (not on a button, link or control inside it).
//  2. (decision 421, a table with a side panel) A click on a row opens the row's panel beside the table: the panel is a Part of the app (data-panel on the row), fetched from this origin only and put in by fragment(); the address gets
//     ?panel=<id> with one entry of the history while it is open (Step.js, decision 1067; another row replaces it), Back, Esc and the close link close it. Any fault: the row's own link is followed. The page writes the same panel itself when its address has ?panel=, which is what works without script.
//  3. (the explorer, decision 421) A right click, a long press (touch) or the menu key on a row opens the row's own menu (the "⋯" at its end) at the pointer; a long press on a phone also starts choosing rows. The columns of the
//     header get a grip to widen them, and the widths are kept in this browser (localStorage, by data-key of the table).
//  4. Choosing several rows (0.x selection.mode 'button'): the check boxes are hidden until "Select" is pressed; a bar shows how many are chosen and holds copies of the bulk buttons; Escape or "Done"
//     ends it (Escape also clears the chosen rows of a table that is not in that mode, decision 559, unless a menu, dropdown or dialog is open). The check boxes and the buttons belong to a form beside the table, so the action is a normal form POST: this script never sends anything.
//  5. (decision 439, from the To-Do app) Shift and a click on a check box chooses the whole range from the last box clicked, as a file explorer does; a right click on a CHOSEN row while more than one row is chosen opens the
//     menu of the selection instead of the row's own: its items are the page's bulk buttons (the same form, name and value), so the same post runs. Without script the bulk buttons are the way (PAGE-01).
//  6. (decision 445, the owner's wish of 9 December 2026) A right click or the menu key on the header opens the menu of the columns the person may hide (Column.Hideable, data-col on the header cell): a tick for each, a click
//     hides or shows it. Kept in this browser by data-key of the table, beside the widths. A group's head spans the columns a name spans one shorter per hidden one; a column that shows only from a width has a cell of its own there.
//  7. (decision 446, from the Docker app) Live values: a table with data-stream follows the page's live stream (stream.js, one connection per address) for the event "cell" ({row, col, text, state, icon}) and puts the new words, or the
//     new state tag, into the cells of that row (data-id) and column (data-live), in the wide cell and in the phone row's second line. Nothing else changes: ticks, search, sort, open groups and the scroll stay.
//     The event "rows" (the 16-hex mark of the whole list, decision 838) is compared with data-rows of the hidden notice .t-changed: another mark shows it, the same mark hides it. No id travels; rows are never added or removed here.
//  8. (decision 882, TablePanel.Under) A table of class has-under shows the panel of a row in a row of its own UNDER it, not beside the table: a click or Enter on the row or its chevron opens it (the part is fetched once per click, as
//     for the side panel; it answers the details alone), again closes it, another row closes the first. The address gets ?panel=<id> the same way; the server writes the same two rows (the details and a hidden one that keeps the tint of every
//     second row) when the address has it. Links, buttons, forms and the speaker inside a row do not open it.
// The words (the count, "Done", the labels) come from data- attributes written by the server.
import { h, icon, word, fragment, styled } from './dom.js';
import { openMenuAt } from './menu-at.js';
import { subscribe } from './stream.js';
import { selectionBar } from './selection-bar.js';
import { opened } from './Step.js';

// the states of a state tag (StateTag of Table.cs and Parts.cs): its look and its icon
const STATES = { ok: ['ok', 'check-circle'], warn: ['gone', 'alert'], blocked: ['danger', 'lock'], hidden: ['no', 'eye-off'], waiting: ['wait', 'clock'] };
const KINDS = ['ok', 'gone', 'danger', 'no', 'wait'];

// the side panel of the document is one window over the page (Step.js): one entry of the history while it is open
let panelStep = null;
function dropPanel() {
  for (const p of document.querySelectorAll('b-panel')) p.remove();
  for (const r of document.querySelectorAll('b-table.has-panel tr.t-row.opened')) r.classList.remove('opened');
}

const LONG_PRESS = 500;
const SLOP = 8;
const MIN_WIDTH = 56;
const FLEX_WIDTH = 160;      // the column that takes what is left keeps at least this much before the others give
const QUERY = 'panel';
const INSIDE = 'a, button, input, label, select, textarea, summary, [role="button"], .t-acts';
const UNDER_INSIDE = INSIDE + ', form, details, b-speak, audio, video';

class BTable extends HTMLElement {
  #bar = null;
  #select = null;
  #word = null;
  #all = null;
  #label = '';
  #onClick = (e) => this.#click(e);
  #onKey = (e) => {
    // Escape belongs to an open menu, dropdown or dialog first (decision 559)
    if (e.key !== 'Escape' || e.defaultPrevented || e.target.closest?.('.dd-list, .menu') || document.querySelector('.dialog[open], .dd-list, details[open] > .menu')) return;
    this.#clear();
  };

  #last = null;
  #bulk = null;
  #filled = new WeakSet();          // the cells that have their copy of the row menu
  #iconWatch = null;
  #under = new Map();               // a row of details a script made -> the row it belongs to
  #timer = 0;
  #from = null;
  #swallow = false;
  #run = null;
  #asked = null;
  #onDoc = (e) => {
    // the close link of the panel: close it here, without a page change (the link is the address without the panel, which is what works without script)
    const close = e.target.closest?.('.side-panel-x, .side-panel-back');
    if (!close || !close.closest('b-panel')) return;
    e.preventDefault();
    this.#closePanel();
  };

  connectedCallback() {
    this.addEventListener('click', this.#onClick);
    this.addEventListener('click', this.#range);
    this.addEventListener('contextmenu', this.#contextmenu);
    this.addEventListener('keydown', this.#menuKey);
    this.addEventListener('pointerdown', this.#pointerdown);
    this.addEventListener('pointermove', this.#pointermove);
    this.addEventListener('pointerup', this.#cancel);
    this.addEventListener('pointercancel', this.#cancel);
    this.addEventListener('click', this.#after, true);
    this.addEventListener('toggle', this.#toggled, true);
    this.addEventListener('change', this.#ticked);
    this.addEventListener('b-updated', this.#updated);
    if (this.classList.contains('has-select')) this.#startChoosing();
    this.#fillMenus();
    if (this.classList.contains('has-panel')) { document.addEventListener('click', this.#onDoc); this.#adoptPanel(); }
    if (this.classList.contains('t-explorer') && this.dataset.resize) this.#startResizing();
    if (this.dataset.cols) this.#startColumns();
    if (this.dataset.stream) {
      const off = [subscribe(this.dataset.stream, 'cell', (data) => this.#cell(data)), subscribe(this.dataset.stream, 'rows', (data) => this.#rows(data))];
      this.#live = () => off.forEach((f) => f());
    }
  }

  disconnectedCallback() {
    this.#room?.disconnect();
    this.#iconWatch?.disconnect();
    this.#iconWatch = null;
    this.removeEventListener('click', this.#onClick);
    this.removeEventListener('click', this.#range);
    this.removeEventListener('contextmenu', this.#contextmenu);
    this.removeEventListener('keydown', this.#menuKey);
    this.removeEventListener('pointerdown', this.#pointerdown);
    this.removeEventListener('pointermove', this.#pointermove);
    this.removeEventListener('pointerup', this.#cancel);
    this.removeEventListener('pointercancel', this.#cancel);
    this.removeEventListener('click', this.#after, true);
    this.removeEventListener('toggle', this.#toggled, true);
    this.removeEventListener('change', this.#ticked);
    this.removeEventListener('b-updated', this.#updated);
    document.removeEventListener('click', this.#onDoc);
    document.removeEventListener('keydown', this.#onKey);
    this.#cancel();
    this.#closeBulk();
    this.#closeCols();
    if (this.#live) { this.#live(); this.#live = null; }
    this.#run?.abort();
    this.#closeBar();
  }

  // ---- the menu of every row: the server wrote ONE menu as a template, with {id} where the row's id belongs and {here} where the page the person is on belongs; every row gets a copy with its own id
  #fillMenus() {
    const tpl = this.querySelector('template.t-menu');
    if (!tpl) return;
    for (const row of this.querySelectorAll('tbody tr.t-row[data-id]')) {
      // without a "⋯" button (TableMenu.Button = false) the menu stands hidden in the cell: only the pointer, the long press and the menu key open it
      const slot = row.querySelector('td.c-act .t-more') ?? row.querySelector('td.c-act');
      if (!slot) continue;
      const name = row.querySelector('td.c-title .t-text')?.textContent.trim();
      if (this.#filled.has(slot)) {                            // a row a live region changed: its menu says the new title
        const label = slot.querySelector('.menu-row-name');
        if (label && name && label.textContent !== name) label.textContent = name;
        continue;
      }
      this.#filled.add(slot);
      const copy = tpl.content.cloneNode(true);
      for (const el of copy.querySelectorAll('*')) for (const a of el.attributes) if (a.value.includes('{id}')) a.value = a.value.replaceAll('{id}', row.dataset.id);
      this.#fit(copy, row);
      // the sheet a phone shows says whose menu it is: the row's title as a quiet first line (the stylesheet shows it only there, round 2b)
      const panel = copy.querySelector('.menu');
      if (name && panel) { const label = document.createElement('div'); label.className = 'menu-label menu-row-name'; label.textContent = name; panel.prepend(label); }
      slot.append(copy);
    }
    this.#roomForIcons();
  }

  // an entry that does not fit this row goes (data-if, data-unless: the row's words, data-f), the lines left around nothing with it; one that is also an icon (data-inrow) gets its button beside the "..."
  #fit(copy, row) {
    const has = new Set((row.dataset.f ?? '').split(' '));
    for (const el of [...copy.querySelectorAll('[data-if], [data-unless]')]) {
      if ((el.dataset.if && !has.has(el.dataset.if)) || (el.dataset.unless && has.has(el.dataset.unless))) (el.closest('form') ?? el).remove();
    }
    const panel = copy.querySelector('.menu');
    if (!panel) return;
    for (const sep of [...panel.querySelectorAll('.menu-sep')]) if (!sep.previousElementSibling || !sep.nextElementSibling || sep.nextElementSibling.classList.contains('menu-sep')) sep.remove();
    const acts = row.querySelector('td.c-act .t-acts');
    if (!acts) return;
    acts.querySelectorAll(':scope > .t-inrow').forEach((old) => old.remove());
    const here = location.pathname + location.search;
    const before = acts.querySelector(':scope > .t-more');
    for (const entry of panel.querySelectorAll('[data-inrow]')) {
      const whole = (entry.closest('form') ?? entry).cloneNode(true);
      const button = whole.matches('form') ? whole.querySelector('button') : whole;
      const label = button.textContent.trim();
      button.className = 'btn tbl quiet icon-only' + (button.classList.contains('danger') ? ' danger-ink' : '');
      button.title = label;
      button.setAttribute('aria-label', label);
      for (const extra of button.querySelectorAll('.grow')) extra.remove();
      for (const next of whole.querySelectorAll('input[name="next"]')) { next.value = here; }
      whole.classList.add('t-inrow');
      acts.insertBefore(whole, before);
    }
  }

  // the icons stand only where the free column keeps its width (data-keep of the menu's template): measured with them shown, and again when the table changes its width
  #roomForIcons = () => {
    const tpl = this.querySelector('template.t-menu');
    const keep = Number(tpl?.dataset.keep);
    const th = this.querySelector('thead th.c-act');
    if (!keep || !th) return;
    if (!this.#iconWatch) { this.#iconWatch = new ResizeObserver(() => requestAnimationFrame(this.#roomForIcons)); this.#iconWatch.observe(this); }
    const off = () => { this.classList.remove('t-icons'); th.style.width = ''; };
    off();
    const n = Math.max(0, ...[...this.querySelectorAll('tbody tr.t-row .t-acts')].map((a) => a.querySelectorAll(':scope > .t-inrow').length));
    if (!n || this.offsetWidth < 640) return;
    this.classList.add('t-icons');
    th.style.width = (n * 30 + 44) + 'px';
    const free = [...this.querySelectorAll('thead th')].filter((c) => !c.matches('.c-sel, .c-act, .c-active, .c-w-n, .c-w-m, .c-w-w, .c-w-s, .c-state') && c.offsetParent);
    if (free.some((c) => c.offsetWidth < keep)) off();
  };

  // a live region put new or changed rows into this table (LiveRegion.js): they get what every row got at the start, and the count of the chosen ones is said again
  #updated = () => {
    this.#fillMenus();
    const heads = [...this.querySelectorAll('thead th')];
    for (const row of this.querySelectorAll('tbody tr.t-row')) heads.forEach((th, at) => { if (th.dataset.col) row.children[at]?.classList.toggle('t-hid', th.classList.contains('t-hid')); });
    for (const [under, row] of this.#under) {
      const gap = under.nextElementSibling?.classList.contains('t-under-gap') ? under.nextElementSibling : null;
      if (row.isConnected && under.isConnected) { if (row.nextElementSibling !== under) row.after(...[under, gap].filter(Boolean)); continue; }
      gap?.remove(); under.remove(); this.#under.delete(under);
    }
    // a group the pager brought spans as the ones that stand (a column the person hid or showed)
    const model = this.querySelector('tbody.t-grp tr.t-group');
    for (const head of this.querySelectorAll('tbody.t-grp tr.t-group')) {
      [...head.children].forEach((td, at) => {
        if (td.matches('.c-gname')) td.colSpan = model.children[at].colSpan;
        else if (td.dataset.col) td.classList.toggle('t-hid', model.children[at].classList.contains('t-hid'));
      });
    }
    if (this.#select || this.#bar || this.#boxes().some((b) => b.checked)) this.#changed();
  };

  #ticked = (e) => { if (this.#select && e.target.matches?.('tbody input.t-check')) this.#changed(); };

  // the page the person is on may have changed since (a panel opened): a form of the menu returns to it
  #open(details, x, y, right = false) {
    const here = location.pathname + location.search;
    for (const input of details.querySelectorAll('input[name="next"]')) if (input.value === '{here}' || input.dataset.here) { input.dataset.here = '1'; input.value = here; }
    openMenuAt(details, x, y, right);
  }

  // ---- the row's menu: right click, the menu key and a long press open the "⋯" menu of the row at the pointer
  #rowMenu(row) { return row?.querySelector('td.c-act b-menu > details'); }

  #contextmenu = (e) => {
    if (this.#colMenu(e)) return;
    const row = e.target.closest('tr.t-row');
    if (!row || !this.contains(row) || e.target.closest('.menu')) return;
    if (this.#bulkMenu(row, e)) return;
    const details = this.#rowMenu(row);
    if (!details) return;
    e.preventDefault();
    if (e.clientX === 0 && e.clientY === 0) { const r = row.getBoundingClientRect(); this.#open(details, r.left + 24, r.bottom); } else this.#open(details, e.clientX, e.clientY);
  };

  // ---- several rows chosen: shift-click chooses a range, a right click on a chosen row opens the menu of the selection (5.)
  #range = (e) => {
    const box = e.target instanceof Element ? e.target.closest('tbody input.t-check') : null;
    if (!box || !this.contains(box)) return;
    const boxes = this.#boxes();
    if (e.shiftKey && this.#last && this.#last !== box && boxes.includes(this.#last)) {
      const [from, to] = [boxes.indexOf(this.#last), boxes.indexOf(box)].sort((a, b) => a - b);
      for (let i = from; i <= to; i++) boxes[i].checked = box.checked;
      this.#changed();
    }
    this.#last = box;
  };

  // the bulk buttons of the selection's form: the page's pill (ActionBar.SelectionForm) or the table's own bulk bar, once each
  #bulkButtons(form) {
    const seen = new Set(), out = [];
    const all = form ? [...document.querySelectorAll('button[form][name]')].filter((b) => b.getAttribute('form') === form && !b.closest('b-table tbody, .menu, .selection-bar')) : [];
    for (const b of all.length ? all : [...this.querySelectorAll('.bulk-actions button[name]')]) {
      const k = b.name + '=' + b.value;
      if (!seen.has(k)) { seen.add(k); out.push(b); }
    }
    return out;
  }

  #bulkMenu(row, e) {
    const mine = row.querySelector('input.t-check');
    const chosen = this.#boxes().filter((b) => b.checked);
    if (!mine?.checked || chosen.length < 2) return false;
    const buttons = this.#bulkButtons(mine.getAttribute('form'));
    if (!buttons.length) return false;
    e.preventDefault();
    this.#closeBulk();
    const items = buttons.map((b) => {
      const item = h('button', { class: 'menu-item' + (b.classList.contains('dgo') || b.classList.contains('danger') ? ' danger' : ''), type: 'submit', role: 'menuitem', name: b.name, value: b.value });
      const form = b.getAttribute('form'); if (form) item.setAttribute('form', form);
      const ic = b.querySelector('.icon'); if (ic) item.append(ic.cloneNode(true));
      item.append(h('span', { class: 'grow' }, b.textContent.trim()));
      return item;
    });
    const summary = h('summary', { hidden: '' });
    const details = h('details', { class: 'menu-wrap' }, summary, h('div', { class: 'menu', role: 'menu' }, ...items));
    this.#bulk = h('b-menu', { class: 't-bulk-menu' }, details);
    document.body.append(this.#bulk);
    details.addEventListener('toggle', () => { if (!details.open) this.#closeBulk(); });
    const x = e.clientX || row.getBoundingClientRect().left + 24, y = e.clientY || row.getBoundingClientRect().bottom;
    openMenuAt(details, x, y);
    return true;
  }

  #closeBulk() { const m = this.#bulk; this.#bulk = null; if (m) setTimeout(() => m.remove()); }

  #menuKey = (e) => {
    if (!(e.key === 'ContextMenu' || (e.shiftKey && e.key === 'F10'))) return;
    if (this.#colMenu(e)) return;
    const row = e.target.closest('tr.t-row');
    if (!row || e.target.closest('.menu')) return;
    const details = this.#rowMenu(row);
    if (!details) return;
    e.preventDefault();
    const r = row.getBoundingClientRect();
    this.#open(details, r.left + 24, r.bottom);
  };

  // the "⋯" of a row opens its list under the button: placed from the window like the pointer's, so the card and the scrolling wrap never clip it
  #toggled = (e) => {
    const d = e.target;
    if (!(d instanceof HTMLDetailsElement) || !d.open || !d.closest('td.c-act') || d.querySelector('.menu.at-pointer')) return;
    const r = d.querySelector('summary').getBoundingClientRect();
    this.#open(d, r.right, r.bottom + 4, true);
  };

  // a long press on a phone: choosing rows starts with this row chosen (a table that cannot choose opens the row's menu)
  #pointerdown = (e) => {
    if (e.pointerType === 'mouse') return;
    const row = e.target.closest('tr.t-row');
    if (!row || !this.contains(row) || e.target.closest('.menu, input, button')) return;
    this.#from = [e.clientX, e.clientY];
    this.#timer = setTimeout(() => {
      this.#swallow = true;                                           // the release after the long press must not follow the link under the finger
      setTimeout(() => { this.#swallow = false; }, 800);
      const [x, y] = this.#from;
      this.#cancel();
      const box = row.querySelector('input.t-check');
      if (box && this.#select) { this.#setSelecting(true); box.checked = true; this.#changed(); }
      else if (this.#rowMenu(row)) this.#open(this.#rowMenu(row), x, y);
    }, LONG_PRESS);
  };

  #pointermove = (e) => {
    if (this.#from && Math.hypot(e.clientX - this.#from[0], e.clientY - this.#from[1]) > SLOP) this.#cancel();
  };

  #cancel = () => { clearTimeout(this.#timer); this.#timer = 0; this.#from = null; };

  #after = (e) => {
    if (!this.#swallow) return;
    this.#swallow = false;
    e.preventDefault();
    e.stopPropagation();
  };

  // ---- the side panel
  #panelOf(row) {
    const src = row.dataset.panel;
    if (!src) return null;
    const url = new URL(src, location.href);
    return url.origin === location.origin ? url : null;
  }

  // the part of a row, fetched from this origin only; null when a newer click took over; a failure follows the row's own link
  async #fetchPanel(row, fallback) {
    const url = this.#panelOf(row);
    if (!url) { if (fallback) location.assign(fallback); return null; }
    this.#run?.abort();
    const control = new AbortController();
    this.#run = control;
    try {
      const answer = await fetch(url, { credentials: 'same-origin', headers: { 'X-Base-Part': '1', Accept: 'text/html' }, signal: AbortSignal.any([control.signal, AbortSignal.timeout(15000)]) });
      if (!answer.ok) throw new Error('status ' + answer.status);
      await styled(answer);
      const markup = await answer.text();
      if (this.#run !== control) return null;
      this.#run = null;
      return markup;
    } catch (error) {
      if (this.#run !== control) return null;
      this.#run = null;
      if (fallback) location.assign(fallback);                         // a panel that did not come: the row's own page
      return null;
    }
  }

  async #openPanel(row, fallback) {
    const markup = await this.#fetchPanel(row, fallback);
    if (markup === null) return;
    const had = document.querySelector('b-panel');      // one the server wrote on a plain address has no entry and gets none
    this.#removePanels();
    document.body.append(fragment(markup));
    for (const r of this.querySelectorAll('tr.t-row.opened')) r.classList.remove('opened');
    row.classList.add('opened');
    const el = document.querySelector('b-panel'), url = this.#address(row.dataset.id);
    if (panelStep?.open && el) panelStep.show(el, url);
    else if (had || !el) history.replaceState(history.state, '', url);
    else panelStep = opened({ el, url, close: dropPanel });
  }

  // a reload, or Back to it: the panel the server wrote stands on its own entry again
  #adoptPanel() {
    const el = document.querySelector('b-panel');
    if (el && history.state?.baseStep && !panelStep?.open && new URL(location.href).searchParams.has(QUERY)) panelStep = opened({ el, close: dropPanel, url: location.href, adopt: true, under: this.#address(null) });
  }

  // ---- the details under a row (8.)
  async #toggleUnder(row, fallback) {
    // a second click, also while the details are still on their way, closes
    if (row.classList.contains('opened') || (this.#run && this.#asked === row)) {
      this.#run?.abort();
      this.#run = null;
      if (row.classList.contains('opened')) { this.#closeUnder(); this.#remember(null); }
      return;
    }
    this.#asked = row;
    const markup = await this.#fetchPanel(row, fallback);
    if (markup === null) return;
    this.#closeUnder();
    const id = 'u-' + row.dataset.id;
    const columns = this.querySelectorAll('thead th:not(.t-hid)').length;     // as the server writes it; Table.css keeps a folded column in that count
    const body = h('div', { class: 't-under-body' }, fragment(markup));
    const under = h('tr', { class: 't-under', id }, h('td', { colspan: columns }, body));
    row.after(under, h('tr', { class: 't-under-gap', hidden: true }));
    this.#under.set(under, row);
    row.classList.add('opened');
    this.#chevron(row, id);
    this.#remember(row.dataset.id);
  }

  #closeUnder() {
    for (const row of this.querySelectorAll('tr.t-row.opened')) {
      row.classList.remove('opened');
      const next = row.nextElementSibling;
      if (next?.classList.contains('t-under')) {
        if (next.nextElementSibling?.classList.contains('t-under-gap')) next.nextElementSibling.remove();
        next.remove();
      }
      this.#chevron(row, null);
    }
  }

  // the chevron says the state and keeps a right address for a new tab: with the panel when closed, without when open
  #chevron(row, controls) {
    const button = row.querySelector('.t-under-btn');
    if (!button) return;
    button.setAttribute('aria-expanded', String(!!controls));
    if (controls) button.setAttribute('aria-controls', controls); else button.removeAttribute('aria-controls');
    const url = new URL(button.getAttribute('href'), location.href);
    if (controls) url.searchParams.delete(QUERY); else url.searchParams.set(QUERY, row.dataset.id);
    button.setAttribute('href', url.pathname + url.search);
  }

  #removePanels() { for (const p of document.querySelectorAll('b-panel')) p.remove(); }

  #closePanel() {
    dropPanel();
    if (panelStep?.open) panelStep.done();      // back to the page's own entry
    else this.#remember(null);
  }

  #address(id) {
    const url = new URL(location.href);
    if (id) url.searchParams.set(QUERY, id); else url.searchParams.delete(QUERY);
    return url;
  }

  #remember(id) { history.replaceState(history.state, '', this.#address(id)); }

  #boxes() { return [...this.querySelectorAll('tbody input.t-check')]; }

  #click(e) {
    const row = e.target.closest('tr.t-row');
    if (!row || !this.contains(row)) return;
    const plain = !e.ctrlKey && !e.metaKey && !e.shiftKey && !e.altKey && e.button === 0;
    const panel = this.classList.contains('has-panel') && row.dataset.panel && plain;
    const under = this.classList.contains('has-under') && row.dataset.panel && plain;
    if (this.classList.contains('has-under') && row.dataset.panel) {
      if (e.target.closest('.t-under-btn')) {                                  // the chevron, also while choosing rows
        if (!under) return;                                                    // with a modifier: the browser follows the link
        e.preventDefault();
        this.#toggleUnder(row, e.target.closest('.t-under-btn').href);
        return;
      }
    }
    // inside a link or a button nothing happens here, except the title's own link of a row that has a panel: that opens the panel, the link is the way without script
    const own = e.target.closest(this.classList.contains('has-under') ? UNDER_INSIDE : INSIDE);
    if (own && !((panel || under) && own === e.target.closest('td.c-title a[href]') && !this.classList.contains('selecting'))) return;
    if (getSelection()?.toString()) return;                                  // somebody is selecting text, not opening the row
    if (this.classList.contains('selecting')) {
      const box = row.querySelector('input.t-check');
      if (box) { box.checked = !box.checked; this.#changed(); }
      return;
    }
    const link = row.querySelector('td.c-title a[href]');
    if (panel) { e.preventDefault(); this.#openPanel(row, link?.href); return; }
    if (under) { e.preventDefault(); this.#toggleUnder(row, link?.href); return; }
    if (!link) { row.querySelector('input.t-fold-in')?.click(); return; }                        // a row with a detail and no link: a click opens the detail
    if (e.ctrlKey || e.metaKey || e.shiftKey || link.target === '_blank') window.open(link.href, '_blank', 'noopener');
    else if (link.hasAttribute('data-dialog')) link.click();                 // the title's link opens a dialog over the list (DialogHost.js): so does its row
    else location.assign(link.href);
  }

  #startChoosing() {
    this.#select = this.querySelector('[data-select]');
    if (!this.#select) return;
    this.#word = this.#select.querySelector('.t-select-label') ?? this.#select;
    this.#label = this.#word.textContent;
    this.#select.addEventListener('click', () => this.#setSelecting(!this.classList.contains('selecting')));
    this.#all = this.querySelector('thead .t-all');
    this.#all?.addEventListener('change', () => { for (const box of this.#boxes()) box.checked = this.#all.checked; this.#changed(); });
  }

  #setSelecting(on) {
    if (this.classList.contains('selecting') === on) return;
    this.classList.toggle('selecting', on);
    this.#word.textContent = on ? word(this, 'done') : this.#label;
    this.#select.setAttribute('aria-pressed', String(on));
    if (on) document.addEventListener('keydown', this.#onKey);
    else {
      document.removeEventListener('keydown', this.#onKey);
      for (const box of this.#boxes()) box.checked = false;
      this.#changed();
    }
  }

  // ends choosing: out of the "Select" mode, or (the explorer, whose check boxes are always there) just no row chosen
  #clear() {
    if (this.classList.contains('selecting')) { this.#setSelecting(false); return; }
    for (const box of this.#boxes()) box.checked = false;
    this.#changed();
  }

  #changed() {
    const boxes = this.#boxes(), n = boxes.filter((b) => b.checked).length;
    for (const box of boxes) box.closest('tr').classList.toggle('selected', box.checked);
    if (this.#all) { this.#all.checked = n > 0 && n === boxes.length; this.#all.indeterminate = n > 0 && n < boxes.length; }
    document.dispatchEvent(new Event('b-selection'));                          // the action pill of the page (ActionPill.js) counts again; boxes set by script send no 'change'
    // Escape clears a chosen row also outside "Select" mode and when the page's action pill, not the table's bar, shows the choice (decision 559); the same function twice is one listener
    if (n === 0 || this.#pilled(boxes)) {
      this.#closeBar();
      if (n > 0) document.addEventListener('keydown', this.#onKey);
      return;
    }
    if (!this.#bar) this.#openBar();
    this.#bar.say(word(this, 'selected').replace('{n}', String(n)));
  }

  // the page's action pill takes over the selection (ActionBar.SelectionForm = the form of the check boxes): the table writes no bar of its own then
  #pilled(boxes) {
    const form = boxes[0]?.getAttribute('form');
    return !!form && [...document.querySelectorAll('b-pillsel')].some((p) => p.dataset.selectForm === form);
  }

  #openBar() {
    this.#bar = selectionBar(this, this.querySelectorAll('.bulk-actions button'), () => this.#clear());
    document.addEventListener('keydown', this.#onKey);
  }

  #room = null;

  // ---- widths of the columns (explorer): a grip on the border between two columns. What one column gains the next one gives, so the border stays where it was let go and nothing else moves. One column (the flexible one: the
  // widest without a width of its own) takes what is left, so the table always fills its room; the widths of the others are kept per table in this browser. A pinned table scrolls sideways, so there a column grows alone (decision 941).
  #startResizing() {
    const key = this.dataset.key ? 'b-table:' + this.dataset.key : null;
    const heads = [...this.querySelectorAll('thead th')];
    const own = (th) => !th.matches('.c-sel, .c-act, .c-active');
    const pinned = () => this.classList.contains('t-pinned');
    const fixed = (th) => th.matches('.c-w-n, .c-w-m, .c-w-w, .c-w-s, .c-state');
    const width = (th) => th.getBoundingClientRect().width;
    const seen = () => heads.filter((th) => own(th) && th.offsetWidth > 0);
    let saved = {};
    try { saved = key ? JSON.parse(localStorage.getItem(key) || '{}') : {}; } catch { saved = {}; }
    if (!saved || typeof saved !== 'object') saved = {};
    const keep = () => { if (key) { try { localStorage.setItem(key, JSON.stringify(saved)); } catch { /* a full or closed store: the widths are for this visit only */ } } };

    // measured without kept widths, so it is the same column at every visit
    let flex = null;
    const choose = () => {
      const all = seen(), free = all.filter((th) => !fixed(th));
      flex = (free.length ? free : all).reduce((a, b) => (!a || width(b) > width(a) + 0.5 ? b : a), null);
    };
    // the kept widths, as long as the flexible column keeps room to be read: what is missing (a smaller window) is taken from the widest kept column first, for now only
    const fit = () => {
      for (const th of heads) th.style.width = '';
      if (!pinned()) choose();
      const kept = heads.filter((th, i) => { const on = own(th) && saved[i] >= MIN_WIDTH && (pinned() || th !== flex); if (on) th.style.width = saved[i] + 'px'; return on; });
      if (pinned() || !flex) return;
      if (kept.length) flex.style.width = 'auto';          // what is left, not the page's share for a title
      const table = this.querySelector('table');
      const missing = () => Math.ceil(Math.max(0, FLEX_WIDTH - flex.offsetWidth) + Math.max(0, table.offsetWidth - table.parentElement.clientWidth));
      kept.sort((a, b) => b.offsetWidth - a.offsetWidth);
      for (const th of kept) { const o = missing(); if (o <= 0) break; th.style.width = Math.max(MIN_WIDTH, th.offsetWidth - o) + 'px'; }
    };
    fit();
    let room = this.clientWidth;
    this.#room?.disconnect();
    this.#room = new ResizeObserver(() => { if (this.clientWidth !== room && !this.querySelector('.t-grip.drag')) { room = this.clientWidth; fit(); } });
    this.#room.observe(this);

    // moves the border at the end of a column: begin() freezes what is seen, to(dx) moves it, end() keeps it
    const border = (th) => {
      const all = seen(), next = pinned() ? null : all[all.indexOf(th) + 1] ?? null;
      const from = new Map(all.map((x) => [x, width(x)]));
      if (!pinned()) for (const [x, w] of from) x.style.width = w + 'px';
      const a = from.get(th), b = next ? from.get(next) : Infinity;
      const least = (x) => (!pinned() && x === flex ? FLEX_WIDTH : MIN_WIDTH);
      return {
        to: (dx) => {
          const d = Math.min(Math.max(dx, Math.min(0, least(th) - a)), Math.max(0, b - least(next)));
          th.style.width = a + d + 'px';
          if (next) next.style.width = b - d + 'px';
        },
        end: () => {
          for (const x of all) {
            const i = heads.indexOf(x);
            if (!pinned() && x === flex) { delete saved[i]; x.style.width = 'auto'; continue; }
            // a column that was not touched and has a width of its own from the page keeps that one
            if (x === th || x === next || saved[i] || (!fixed(x) && !pinned())) saved[i] = Math.round(width(x)); else x.style.width = '';
          }
          keep();
        },
      };
    };
    heads.forEach((th) => {
      if (!own(th)) return;
      const grip = h('span', { class: 't-grip', role: 'separator', 'aria-orientation': 'vertical', 'aria-label': this.dataset.resize, title: this.dataset.resize, tabindex: '0' });
      const last = () => !pinned() && seen().at(-1) === th;
      grip.addEventListener('pointerdown', (e) => {
        if (e.button !== 0 || last()) return;
        e.preventDefault();
        const startX = e.clientX, line = border(th);
        let moved = false;
        grip.setPointerCapture(e.pointerId);
        grip.classList.add('drag');
        const move = (m) => { moved = true; line.to(m.clientX - startX); };
        const end = () => {
          grip.classList.remove('drag');
          grip.removeEventListener('pointermove', move);
          grip.removeEventListener('pointerup', end);
          grip.removeEventListener('pointercancel', end);
          if (moved) line.end(); else fit();
        };
        grip.addEventListener('pointermove', move);
        grip.addEventListener('pointerup', end);
        grip.addEventListener('pointercancel', end);
      });
      // a click that ends a drag is no click on the header's sort link
      grip.addEventListener('click', (e) => { e.preventDefault(); e.stopPropagation(); });
      // twice on the border: the page's own widths again
      grip.addEventListener('dblclick', (e) => { e.preventDefault(); e.stopPropagation(); saved = {}; fit(); keep(); });
      // the keyboard moves the border by 16 px with the arrows
      grip.addEventListener('keydown', (k) => {
        if ((k.key !== 'ArrowLeft' && k.key !== 'ArrowRight') || last()) return;
        k.preventDefault();
        const line = border(th);
        line.to(k.key === 'ArrowRight' ? 16 : -16);
        line.end();
      });
      th.append(grip);
    });
  }

  // ---- live values of cells (7.)
  #live = null;

  #rows(data) {
    const mark = String(data).trim();
    if (!/^[0-9a-f]{16}$/.test(mark)) return;
    const notice = this.querySelector(':scope > .t-changed[data-rows]');
    if (notice) notice.hidden = mark === notice.dataset.rows;
  }

  #cell(data) {
    let v;
    try { v = JSON.parse(data); } catch { return; }
    if (!v || typeof v.row !== 'string' || typeof v.col !== 'string' || typeof v.text !== 'string') return;
    const state = typeof v.state === 'string' ? STATES[v.state] : null;
    for (const row of this.querySelectorAll(`tr.t-row[data-id="${CSS.escape(v.row)}"]`)) {
      for (const cell of row.querySelectorAll(`[data-live="${CSS.escape(v.col)}"]`)) {
        if (state) {
          let badge = cell.querySelector('.badge');
          if (!badge) { badge = h('span', { class: 'badge fixed' }); cell.replaceChildren(badge); }
          badge.classList.remove(...KINDS);
          badge.classList.add(state[0]);
          badge.replaceChildren(icon(this, typeof v.icon === 'string' && /^[a-z0-9-]{1,40}$/.test(v.icon) ? v.icon : state[1]), document.createTextNode(v.text));     // the app's own icon of the state, as StateTag(Icon = ...) (decision 448)
        } else {
          const target = cell.querySelector(':scope > a') ?? cell;     // a cell that is the row's link keeps its link
          if (target.textContent !== v.text) target.textContent = v.text;
        }
      }
    }
  }

  // ---- the columns the person may hide (6.)
  #cols = null;
  #colsKey() { return this.dataset.key ? 'b-table-cols:' + this.dataset.key : null; }

  #startColumns() {
    const key = this.#colsKey();
    let saved = {};
    try { saved = key ? JSON.parse(localStorage.getItem(key) || '{}') : {}; } catch { saved = {}; }
    for (const th of this.querySelectorAll('thead th[data-col]')) {
      const hide = saved[th.dataset.col];
      if (typeof hide === 'boolean' && hide !== th.classList.contains('t-hid')) this.#setHidden(th, hide);
    }
  }

  #setHidden(th, hide) {
    if (th.classList.contains('t-hid') === hide) return;
    const col = th.dataset.col;
    const at = [...th.parentElement.children].indexOf(th);
    th.classList.toggle('t-hid', hide);
    for (const tr of this.querySelectorAll('tbody tr')) {
      if (tr.classList.contains('t-row')) { tr.children[at]?.classList.toggle('t-hid', hide); continue; }
      if (tr.classList.contains('t-under')) { tr.cells[0].colSpan += hide ? -1 : 1; continue; }
      if (!tr.classList.contains('t-group')) continue;
      // a group's head: the empty cell of a column that shows from a width, else the name's span
      const own = [...tr.children].find((td) => td.dataset.col === col);
      if (own) { own.classList.toggle('t-hid', hide); continue; }
      const name = tr.querySelector('td.c-gname');
      if (name) name.colSpan = Math.max(1, name.colSpan + (hide ? -1 : 1));
    }
  }

  #colMenu(e) {
    if (!(e.target instanceof Element) || !e.target.closest('thead') || !this.contains(e.target)) return false;
    const heads = [...this.querySelectorAll('thead th[data-col]')];
    if (!heads.length) return false;
    e.preventDefault();
    this.#closeCols();
    const items = heads.map((th) => {
      const shown = !th.classList.contains('t-hid');
      const label = (th.querySelector('.t-sort') ?? th).textContent.trim();
      const item = h('button', { class: 'menu-item', type: 'button', role: 'menuitemcheckbox', 'aria-checked': String(shown) }, shown ? icon(this, 'check') : h('span', { class: 'icon', 'aria-hidden': 'true' }), h('span', { class: 'grow', text: label }));
      item.addEventListener('click', () => {
        this.#setHidden(th, shown);
        const key = this.#colsKey();
        if (key) {
          let saved = {};
          try { saved = JSON.parse(localStorage.getItem(key) || '{}'); } catch { saved = {}; }
          saved[th.dataset.col] = shown;
          try { localStorage.setItem(key, JSON.stringify(saved)); } catch { /* a full or closed store: for this visit only */ }
        }
        details.open = false;
      });
      return item;
    });
    const details = h('details', { class: 'menu-wrap' }, h('summary', { hidden: '' }), h('div', { class: 'menu', role: 'menu', 'aria-label': this.dataset.cols }, ...items));
    this.#cols = h('b-menu', { class: 't-cols-menu' }, details);
    document.body.append(this.#cols);
    details.addEventListener('toggle', () => { if (!details.open) this.#closeCols(); });
    let x = e.clientX, y = e.clientY;
    if (!x && !y) { const r = (e.target.closest('th') ?? e.target).getBoundingClientRect(); x = r.left + 12; y = r.bottom; }
    openMenuAt(details, x, y);
    return true;
  }

  #closeCols() { const m = this.#cols; this.#cols = null; if (m) setTimeout(() => m.remove()); }

  #closeBar() {
    if (this.#bar) { this.#bar.remove(); this.#bar = null; }
    if (!this.classList.contains('selecting')) document.removeEventListener('keydown', this.#onKey);
  }
}

customElements.define('b-table', BTable);
