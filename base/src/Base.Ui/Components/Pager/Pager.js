// <b-pager>: what the pager of the base does with script (CODE-06). Without it the pager is a real link with a cursor or a page number in its address (LIST-01). Endless: the next rows are asked when the end comes near, in the
// page or in the area that scrolls around the list, and go on while the end stays in view. A link with data-part is a Part of this server that answers one wrapper (a ul) with the items, then the next pager; a pager with
// data-whole asks the next whole page and takes the rows of the same list from it: a list, the days of a day list or the rows of a table (with its groups). Without a list to go on with the link stays.
// Rows are only added, never removed. A fault says so with "Try again".
// A list with page numbers (data-page): the rows before the page it started on come when the person scrolls up, with nothing moving under the eyes; the address follows the page in view; "Page x of y" (the key in the page's bar,
// the card in a window or a sheet) jumps and chooses the rows of a page (a cookie the server reads).
// A list whose rows an app's own script holds (data-held, Pager.Held): nothing is loaded and the address is left alone. The app says where the person is with show(page, total); a jump is the event "b-page" ({ page }), another
// number of rows per page the event "b-size" ({ size }).
import { fragment, styled, linked, inert } from './dom.js';

const LIMIT_MS = 20000;
const AHEAD = 600;
const SHEET = /^\/a\/[0-9a-f]{16}\/[A-Za-z0-9._\/-]+\.css$/;
const WIDE = '(min-width: 900px)';
const busy = new WeakSet();          // lists whose rows are on their way: never two at once

async function ask(address, headers) {
  const url = new URL(address, location.href);
  if (url.origin !== location.origin) throw new Error('rows come from this server only');
  const answer = await fetch(url, { credentials: 'same-origin', headers: { Accept: 'text/html', ...headers }, signal: AbortSignal.timeout(LIMIT_MS), redirect: 'error' });
  if (!answer.ok || new URL(answer.url).origin !== location.origin) throw new Error('status ' + answer.status);
  await styled(answer);
  return answer.text();
}

const withPage = (address, page) => {
  const url = new URL(address, location.href);
  if (page > 1) url.searchParams.set('page', page); else url.searchParams.delete('page');
  return url;
};

const fill = (text, values) => text.replace(/\{(\w+)\}/g, (all, name) => values[name] ?? all);

// a group that goes on in the next rows (a day of a day list, a group of a table) is not begun twice: its rows join the one that stands
const groupKey = (el) => el.dataset.day ?? (el.matches('tbody.t-grp') ? el.querySelector('tr.t-group input.t-fold-in')?.getAttribute('aria-label') : null);
const entries = (group) => (group.dataset.day ? [...group.querySelector('.day-rows').children] : [...group.querySelectorAll(':scope > tr:not(.t-group)')]);

function join(list, rows, before) {
  // a list with headings between its rows (SplitList groups): the heading that stands last is not begun again
  if (!before && rows[0]?.matches('li.split-group') && [...list.querySelectorAll(':scope > li.split-group')].at(-1)?.textContent === rows[0].textContent) rows.shift();
  const groups = list.querySelectorAll(':scope > section.day, :scope > tbody.t-grp');
  const here = groups[before ? 0 : groups.length - 1];
  const at = before ? rows.length - 1 : 0;
  const more = rows[at];
  const key = here && more ? groupKey(here) : null;
  if (key == null || groupKey(more) !== key) return;
  const items = entries(more);
  for (const el of items) el.dataset.paged = '';     // rows that came after the page (an endless list): the walkthrough's guard of decision 878 knows them by this
  if (here.dataset.day) here.querySelector('.day-rows')[before ? 'prepend' : 'append'](...items);
  else if (before) here.querySelector('tr.t-group').after(...items);
  else here.append(...items);
  rows.splice(at, 1);
}

// only what the list does not hold yet; the rows that belong to a table row (its detail, its open details) follow it
function unseen(list, rows) {
  const { rowKey, rowsOf } = window.baseList;
  const have = new Set(rowsOf(list).map(rowKey).filter(Boolean));
  let keep = true;
  return rows.filter((row) => {
    if (row.matches('tr:not(.t-row)')) return keep;
    const key = row.matches('tbody, section') ? '' : rowKey(row);
    return (keep = !key || !have.has(key));
  });
}

class BPager extends HTMLElement {
  #watch = null;
  #root = null;
  #last = 0;
  #frame = 0;
  #failedBefore = false;
  #touch = 0;
  #current = 0;
  #listening = null;
  #onClick = (e) => this.#click(e);
  #onChange = (e) => this.#change(e);
  #onKeyIn = (e) => { if (e.key === 'Enter' && e.target.matches?.('.pg-card input[type=number]')) { e.preventDefault(); this.#jump(e.target.value); } };
  #onResize = () => { if (this.#watch && window.baseList.scrollerOf(this) !== this.#root) this.#observe(); };

  get #paged() { return 'page' in this.dataset; }
  get #held() { return 'held' in this.dataset; }
  get #pages() { return Math.max(1, Math.ceil(Number(this.dataset.total) / Number(this.dataset.size))); }
  get #lo() { return Number(this.dataset.lo); }
  get #hi() { return Number(this.dataset.hi); }

  connectedCallback() {
    this.addEventListener('click', this.#onClick);
    this.addEventListener('change', this.#onChange);
    this.addEventListener('keydown', this.#onKeyIn);
    addEventListener('resize', this.#onResize);
    if (this.#held) { this.#startHeld(); return; }
    // no list to go on with: the link stays a link
    if (!this.#list()) { this.dataset.state = 'plain'; return; }
    if (this.#paged) this.#startPaged();
    if (this.back) this.comeBack();
    else if (this.dataset.state !== 'failed') this.#observe();
  }

  disconnectedCallback() {
    this.removeEventListener('click', this.#onClick);
    this.removeEventListener('change', this.#onChange);
    this.removeEventListener('keydown', this.#onKeyIn);
    removeEventListener('resize', this.#onResize);
    this.#listening?.abort();
    this.#listening = null;
    if (this.#frame) { cancelAnimationFrame(this.#frame); this.#frame = 0; }
    this.#unwatch();
  }

  // the rows the person left from are asked again, then the row is put where it stood
  async comeBack() {
    const back = this.back;
    if (!back) return;
    this.#unwatch();
    for (let i = 0; i < 100 && !back.ready() && back.more(); i++) {
      if (!await this.load()) break;
      if (this.back !== back) return;          // another pager took this one's place and goes on with it
    }
    this.back = null;
    back.done();
    this.#observe();
  }

  #observe() {
    this.#unwatch();
    if (typeof IntersectionObserver !== 'function' || !this.isConnected || this.dataset.state === 'end' || this.dataset.state === 'plain') return;
    this.#root = window.baseList.scrollerOf(this);
    this.#watch = new IntersectionObserver((entries) => { if (entries.some((e) => e.isIntersecting)) this.load(); }, { root: this.#root, rootMargin: `0px 0px ${AHEAD}px 0px` });
    this.#watch.observe(this);
  }

  #unwatch() {
    this.#watch?.disconnect();
    this.#watch = null;
  }

  #list(doc = document, pager = this) { return window.baseList.listOf(pager, doc); }

  // the rows of the next (or an earlier) piece and, for a list without page numbers, the pager that follows them
  async #rows(link, page) {
    const part = page ? this.dataset.part : link.dataset.part;
    if (part) {
      const address = new URL(part, location.href);
      if (page) { address.searchParams.set('page', page); address.searchParams.set('size', this.dataset.size); }
      const box = fragment(await ask(address, { 'X-Base-Part': '1' })).firstElementChild;
      if (!box) throw new Error('no rows');
      const next = box.querySelector('b-pager');
      next?.remove();
      next?.querySelector('b-listback')?.remove();
      // a day list answers its days inside a box of their own
      return { rows: [...(box.querySelector(':scope > .day-days') ?? box).children], next };
    }
    const doc = new DOMParser().parseFromString(await ask(page ? withPage(location.href, page) : link.getAttribute('href'), {}), 'text/html');
    const from = this.#list(doc);
    if (!from) throw new Error('no rows');
    await linked([...doc.querySelectorAll('link[rel="stylesheet"]')].map((l) => l.getAttribute('href')).filter((href) => SHEET.test(href)));
    const next = page ? null : [...doc.querySelectorAll('b-pager')].find((p) => this.#list(doc, p) === from) ?? null;
    next?.querySelector('b-listback')?.remove();
    // of a table with groups the groups are taken, not its head
    const found = from.tagName === 'TABLE' ? [...from.querySelectorAll(':scope > tbody')] : [...from.children];
    const rows = found.map((row) => inert(document.importNode(row, true)));
    return { rows, next: next && inert(document.importNode(next, true)) };
  }

  // the next rows (before: the earlier ones); true when some came
  async load(before = false) {
    const link = this.querySelector('a.pager-go') ?? this.querySelector('a.pager-retry');
    this.#failedBefore = before;
    const list = this.#list();
    if (!link || !list || busy.has(list) || !this.isConnected) return false;
    const page = this.#paged ? (before ? this.#lo - 1 : this.#hi + 1) : 0;
    if (this.#paged && (page < 1 || page > this.#pages)) return false;
    busy.add(list);
    if (!before) this.dataset.state = 'busy';
    list.setAttribute('aria-busy', 'true');
    try {
      const { rows, next } = await this.#rows(link, page);
      if (!this.isConnected) return false;
      join(list, rows, before);
      const fresh = unseen(list, rows);
      for (const row of fresh) row.dataset.paged = '';
      if (page) for (const row of fresh) row.dataset.pg = page;
      if (before) this.#prepend(list, fresh); else list.append(...fresh);
      list.dispatchEvent(new CustomEvent('b-updated', { bubbles: true }));
      this.#count(list);
      busy.delete(list);
      if (page) {
        if (before) this.dataset.lo = page; else this.dataset.hi = page;
        if (before && this.dataset.state === 'failed') this.dataset.state = this.#hi >= this.#pages ? 'end' : '';
        if (!before) {
          this.dataset.state = page >= this.#pages ? 'end' : '';
          // a new observer asks again at once when the end is still in view
          if (page >= this.#pages) this.#unwatch(); else this.#observe();
        }
        this.#follow();
        return true;
      }
      const again = next?.querySelector('a.pager-go');
      // a pager that leads to itself would ask for ever
      if (again && again.getAttribute('href') !== link.getAttribute('href')) { next.back = this.back; this.back = null; this.replaceWith(next); }
      else { this.#unwatch(); this.dataset.state = 'end'; this.querySelector('.pager').remove(); }     // the element stays: the way back to a row needs it
      return true;
    } catch {
      this.#unwatch();                 // no more asking by itself; "Try again" asks
      this.dataset.state = 'failed';
      return false;
    } finally {
      busy.delete(list);
      list.removeAttribute('aria-busy');
    }
  }

  // "50 shown" (the words of table.shown) follows the rows that are loaded
  #count(list) {
    const n = list.matches('.day-days') ? list.querySelectorAll('li.day-item').length : window.baseList.rowsOf(list).length;
    for (const el of (window.baseList.boxOf(this) ?? this.parentElement).querySelectorAll('[data-shown]')) el.textContent = el.dataset.shown.replace('{n}', n);
  }

  #click(e) {
    if (e.ctrlKey || e.metaKey || e.shiftKey || e.button) return;   // a new tab or window: the real link
    if (this.dataset.state === 'plain') return;
    const link = e.target.closest('a.pager-retry, a[data-part]');
    if (link && this.contains(link)) { e.preventDefault(); this.load(this.#failedBefore); return; }
    const step = e.target.closest('.pg-card [data-step]');
    if (step) this.#jump(this.#current + Number(step.dataset.step));
  }

  /* ---- a list with page numbers ---- */

  #startPaged() {
    this.dataset.lo = this.dataset.lo || this.dataset.page;
    this.dataset.hi = this.dataset.hi || this.dataset.page;
    if (this.#hi >= this.#pages) this.dataset.state = 'end';
    const list = this.#list();
    if (!list) return;
    for (const row of window.baseList.rowsOf(list)) row.dataset.pg = row.dataset.pg || this.dataset.page;
    this.#current = Number(this.dataset.page);
    (list.closest('.table-panel') ?? list).style.overflowAnchor = 'none';          // this script keeps the place when rows come in above
    this.#listening = new AbortController();
    const signal = this.#listening.signal;
    const root = window.baseList.scrollerOf(this) ?? window;
    this.#last = root === window ? scrollY : root.scrollTop;
    // earlier rows come only when the person moves up: a scroll, a wheel, a finger or a key
    root.addEventListener('scroll', () => {
      const at = root === window ? scrollY : root.scrollTop;
      if (at < this.#last) this.#earlier();
      this.#last = at;
      if (!this.#frame) this.#frame = requestAnimationFrame(() => { this.#frame = 0; this.#follow(); });
    }, { passive: true, signal });
    root.addEventListener('wheel', (e) => { if (e.deltaY < 0) this.#earlier(); }, { passive: true, signal });
    root.addEventListener('touchstart', (e) => { this.#touch = e.touches[0].clientY; }, { passive: true, signal });
    root.addEventListener('touchmove', (e) => { if (e.touches[0].clientY > this.#touch + 8) this.#earlier(); }, { passive: true, signal });
    document.addEventListener('keydown', (e) => { if (['ArrowUp', 'PageUp', 'Home'].includes(e.key) && !e.target.closest?.('input, textarea, select')) this.#earlier(); }, { signal });
    // on the window, before the document: the sheet's own click (BottomSheet.js) must not open it on a wide screen
    window.addEventListener('click', (e) => this.#key(e), { capture: true, signal });
    this.#labels();
  }

  #startHeld() {
    this.#current = Number(this.dataset.page);
    this.#listening = new AbortController();
    window.addEventListener('click', (e) => this.#key(e), { capture: true, signal: this.#listening.signal });
    this.#labels();
  }

  // the app's script says which page is in view and how many rows there are
  show(page, total = Number(this.dataset.total)) {
    this.dataset.total = total;
    this.#current = Math.min(this.#pages, Math.max(1, page));
    this.#labels();
  }

  // the start of the list is near: the page before it
  #earlier() {
    const list = this.#list();
    if (!list || this.#lo <= 1) return;
    const root = window.baseList.scrollerOf(list);
    if (list.getBoundingClientRect().top - (root ? root.getBoundingClientRect().top : 0) > -AHEAD) this.load(true);
  }

  // rows above: the row that was first stays where it is
  #prepend(list, rows) {
    // a list with headings between its rows (SplitList groups): the heading that stood first goes when the rows above it end in the same group
    const first = list.firstElementChild;
    const double = first?.matches('li.split-group') && rows.findLast((row) => row.matches('li.split-group'))?.textContent === first.textContent ? first : null;
    const anchor = double ? double.nextElementSibling : first;
    const box = window.baseList.scrollerOf(list);
    const was = anchor?.getBoundingClientRect().top ?? 0;
    list.prepend(...rows);
    double?.remove();
    if (!anchor) return;
    const by = anchor.getBoundingClientRect().top - was;
    if (box) box.scrollTop += by; else scrollBy({ top: by, behavior: 'instant' });
  }

  // the first row under the head of the view
  #seen() {
    const list = this.#list();
    if (!list) return null;
    const root = window.baseList.scrollerOf(list);
    const head = root ? null : document.querySelector('.shell-head');
    // a table's head may stick over the rows
    const under = list.closest('table')?.tHead?.getBoundingClientRect().bottom ?? 0;
    const top = Math.max(under, root ? root.getBoundingClientRect().top : Math.max(0, head?.getBoundingClientRect().bottom ?? 0));
    return window.baseList.rowsOf(list).find((row) => row.getBoundingClientRect().bottom > top + 8) ?? null;
  }

  #follow() {
    const page = Number(this.#seen()?.dataset.pg || this.#current);
    if (page === this.#current) return;
    this.#current = page;
    history.replaceState(history.state, '', withPage(location.href, page));
    this.#labels();
  }

  /* ---- "Page x of y" ---- */

  #keys() { return document.querySelectorAll(`.pg-key[data-pg="${this.dataset.key}"]`); }

  #labels() {
    const number = new Intl.NumberFormat(document.documentElement.lang || undefined);
    const size = Number(this.dataset.size), total = Number(this.dataset.total), page = this.#current;
    const words = fill(this.dataset.of, { page, total: this.#pages });
    for (const key of this.#keys()) key.querySelector('.pg-text').textContent = words;
    for (const title of this.querySelectorAll('.pg-now, .sheet-title')) title.textContent = words;
    const range = fill(this.dataset.range, { from: number.format(total ? (page - 1) * size + 1 : 0), to: number.format(Math.min(total, page * size)), total: number.format(total) });
    for (const card of this.querySelectorAll('.pg-card')) {
      card.querySelector('.pg-range').textContent = range;
      const field = card.querySelector('input[type=number]');
      if (document.activeElement !== field) field.value = page;
      card.querySelector('[data-step="-1"]').disabled = page <= 1;
      card.querySelector('[data-step="1"]').disabled = page >= this.#pages;
    }
  }

  // the key in the bar: on a wide screen it opens the window beside it; on a phone it is the link to the sheet
  #key(e) {
    const key = e.target.closest?.(`a.pg-key[data-pg="${this.dataset.key}"]`);
    if (!key || e.button || e.ctrlKey || e.metaKey || e.shiftKey) return;
    key.closest('.menu:popover-open')?.hidePopover();
    const pop = this.querySelector('.pg-pop');
    this.#labels();
    if (!matchMedia(WIDE).matches || !pop?.showPopover) return;
    e.preventDefault();
    e.stopImmediatePropagation();
    if (pop.matches(':popover-open')) { pop.hidePopover(); return; }
    pop.showPopover();
    const anchor = key.getBoundingClientRect().height ? key : document.querySelector('.page-more-btn') ?? key;
    const at = anchor.getBoundingClientRect(), width = pop.offsetWidth, gap = 8;
    pop.style.inset = 'auto';
    pop.style.margin = '0';
    pop.style.left = Math.min(Math.max(gap, at.right - width), innerWidth - width - gap) + 'px';
    if (at.top > innerHeight / 2) pop.style.bottom = (innerHeight - at.top + gap) + 'px'; else pop.style.top = (at.bottom + gap) + 'px';
    pop.querySelector('input[type=number]').focus({ preventScroll: true });
  }

  #jump(value) {
    const page = Math.min(this.#pages, Math.max(1, Math.round(Number(value)) || 1));
    for (const field of this.querySelectorAll('.pg-card input[type=number]')) field.value = page;          // what was typed may lie past the end
    if (page === this.#current) return;
    if (!this.#held) { this.#open(page); return; }
    this.show(page);
    this.dispatchEvent(new CustomEvent('b-page', { bubbles: true, detail: { page } }));
  }

  // the page of the server, without the sheet's fragment (it would open again)
  #open(page) {
    const url = withPage(location.href, page);
    url.hash = '';
    url.searchParams.delete('size');
    location.assign(url);
  }

  #change(e) {
    const field = e.target;
    if (field.matches('.pg-card input[type=number]')) { this.#jump(field.value); return; }
    if (!field.matches('.pg-card input[type=radio]')) return;
    const size = Number(field.value), old = Number(this.dataset.size);
    document.cookie = `${this.dataset.cookie}=${size}; Path=/; Max-Age=31536000; SameSite=Lax${location.protocol === 'https:' ? '; Secure' : ''}`;
    if (this.#held) {
      this.dataset.size = size;
      for (const other of this.querySelectorAll('.pg-card input[type=radio]')) other.checked = Number(other.value) === size;          // the window and the sheet say the same
      this.show(this.#current);
      this.dispatchEvent(new CustomEvent('b-size', { bubbles: true, detail: { size } }));
      return;
    }
    // the page that holds the first row in view, and that row where it stands
    const list = this.#list(), row = this.#seen();
    const index = row ? (Number(row.dataset.pg) - 1) * old + window.baseList.rowsOf(list).filter((r) => r.dataset.pg === row.dataset.pg).indexOf(row) : 0;
    const page = Math.floor(index / size) + 1;
    if (row) { this.dataset.lo = page; window.baseList.remember(this, row, list, true); }
    this.#open(page);
  }
}

customElements.define('b-pager', BPager);
