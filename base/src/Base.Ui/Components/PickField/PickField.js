// <b-choose>: what PickField and PickList do with script (CODE-06). The server wrote a plain form with radio buttons and groups that fold with the browser's own details; this adds: the field's key opens its window, the
// search narrows the rows, a choice is written into the field (or sends the form of a list that only asks this), and a key "new" or "edit" lays the app's own dialog page over the window; when that is saved the rows are
// read anew from data-pf-source and the new one (?made=<id> of the redirect) is chosen. Folding is the browser's.
import { fold, inert, styled } from './dom.js';
import { shown } from './PickMatch.js';

const ASK = { 'X-Base': '1', 'X-Base-Dialog': '1' };
const wide = () => !matchMedia('(pointer: coarse)').matches;
const same = (href) => new URL(href, location.href).origin === location.origin;
const nameOf = (row) => row.querySelector('.pf-name > span')?.textContent ?? '';
// a row's sign: what stands before its name
const signOf = (row) => { const face = [...row.children]; return face.slice(0, face.findIndex((n) => n.matches('.pf-name'))).filter((n) => n.tagName !== 'INPUT'); };
// what a box of the tree is, also after the rows were read anew: its value, or its name where it posts none (a heading)
const keyOf = (box) => (box.name ? box.value : '\0' + box.closest('.ck-item').querySelector('.pf-name > span').textContent);
// the closed field says no figure: a row's clone leaves it behind
const unvalued = (face) => { face.querySelector('.pf-end')?.remove(); face.querySelector('.pf-valued')?.classList.remove('pf-valued'); };

class BChoose extends HTMLElement {
  #win = null;
  #was = null;                                             // several: the boxes as they were when the window opened

  connectedCallback() {
    if (this.dataset.wired !== undefined) return;       // moved in the page: the listeners came along
    this.dataset.wired = '';
    this.#win = this.querySelector(':scope > .pf-win');
    if (this.hasAttribute('data-pf-many')) { this.#many(); return; }
    this.addEventListener('click', (e) => this.#click(e));
    this.addEventListener('change', (e) => this.#changed(e));
    this.addEventListener('keydown', (e) => this.#key(e));
    this.addEventListener('input', (e) => { if (e.target.matches('[data-pf-find]')) { e.stopPropagation(); this.#narrow(e.target.value); } });
    this.#win?.addEventListener('close', () => { this.#empty(); this.querySelector('[data-pf-open]')?.focus(); });
  }

  get #list() { return this.querySelector('.pf-list'); }
  get #find() { return this.querySelector('[data-pf-find]'); }
  #inputs() { return [...this.#list.querySelectorAll('input')]; }
  #seen() { return this.#inputs().filter((i) => i.closest('.pf-row').checkVisibility()); }

  #open() {
    this.#win.showModal();
    const on = this.#list.querySelector('input:checked');
    on?.closest('.pf-row').scrollIntoView({ block: 'center' });
    if (wide()) (this.#find ?? on ?? this.#inputs()[0])?.focus({ preventScroll: true });
    else { this.#win.tabIndex = -1; this.#win.focus({ preventScroll: true }); }      // a finger: no keyboard over the list unasked
  }

  #click(e) {
    const at = e.target;
    if (at.closest('[data-pf-open]')) { this.#open(); return; }
    if (at === this.#win || at.closest('[data-pf-close]')) { this.#win.close(); return; }
    const key = at.closest('button');
    if (key?.hasAttribute('data-pf-take')) this.#choose(this.#inputs().find((i) => i.value === key.dataset.pfTake));
    else if (key?.hasAttribute('data-pf-card')) this.#lay(key.dataset.pfCard);
    else if (!at.matches('input') && at.closest('.pf-row')?.querySelector('input:checked')) this.#taken();      // a press on the chosen row
  }

  #changed(e) {
    if (!e.target.matches('.pf-list input')) return;
    if (this.#win) this.#show();
    this.#taken();
  }

  #choose(input) {
    if (!input) return;
    if (input.checked) { this.#taken(); return; }
    input.checked = true;
    input.dispatchEvent(new Event('change', { bubbles: true }));
  }

  // what is chosen: the window of a field closes; a list that only asks this sends its form
  #taken() {
    if (this.#win) this.#win.close();
    else if (this.hasAttribute('data-pf-submits')) (this.closest('form') ?? this.querySelector('form[method="post"]'))?.requestSubmit();      // CategoryPicker holds its own form
  }

  // the field shows the chosen row as the server would have written it
  #show() {
    const row = this.#list.querySelector('input:checked')?.closest('.pf-row');
    if (!row) return;
    const now = this.querySelector('.pf-now');
    const over = row.closest('.pf-kids')?.closest('.pf-item').querySelector('.pf-head > .pf-row');
    const sign = row.dataset.pfBorrow !== undefined && over ? signOf(over) : signOf(row);
    now.replaceChildren(...[...sign, row.querySelector(':scope > .pf-name')].map((c) => c.cloneNode(true)));
    unvalued(now);
    const head = over?.matches('.pf-title') ? null : over;
    if (!head) return;
    let sub = now.querySelector('.pf-sub');
    if (!sub) { sub = document.createElement('span'); sub.className = 'pf-sub'; now.querySelector('.pf-name').append(sub); }
    sub.textContent = nameOf(head);
  }

  #narrow(text) {
    const list = this.#list, q = text.trim();
    if (!list) return;                                               // a choice of several narrows its own (CheckTree.js)
    list.classList.toggle('finding', q !== '');                      // what is typed shows its hits inside folded groups too (CSS)
    const recent = this.querySelector('.pf-recent');
    if (recent) recent.hidden = q !== '';
    const items = [...list.querySelectorAll('.pf-item')];
    const seen = shown(items.map((i) => ({ name: nameOf(i.querySelector('.pf-row')), parent: items.indexOf(i.parentElement.closest('.pf-item')) })), q);
    items.forEach((item, i) => { item.hidden = !seen[i]; });
    this.querySelector('.pf-nothing').hidden = seen.includes(true);
  }

  #empty() {
    const find = this.#find;
    if (find && !find.name) { find.value = ''; this.#narrow(''); }
  }

  // arrows walk the rows without choosing, Enter chooses; in the search it takes the first hit and never sends the form
  #key(e) {
    const find = e.target.matches('[data-pf-find]'), row = e.target.matches('.pf-list input');
    if (!find && !row) return;
    if (e.key === 'Enter') {
      if (find && e.target.form && e.target.name) return;           // a search of the server: Enter asks it
      e.preventDefault();
      const q = fold(e.target.value.trim());
      if (row) this.#choose(e.target);
      else if (q) this.#choose(this.#seen().find((i) => fold(i.closest('.pf-row').querySelector('.pf-name').textContent).includes(q)));
      return;
    }
    if (e.key !== 'ArrowDown' && e.key !== 'ArrowUp') return;
    e.preventDefault();                                             // a radio button's own arrows would choose
    const seen = this.#seen(), next = find ? 0 : seen.indexOf(e.target) + (e.key === 'ArrowDown' ? 1 : -1);
    if (next < 0) this.#find?.focus(); else seen[next]?.focus();
  }

  // ---- several (PickManyField): the window holds a CheckTree, which turns the boxes and searches itself; what is ticked counts once it is applied
  get #boxes() { return [...this.#win.querySelectorAll('.ck-list input')]; }
  #ticked() { return this.#boxes.filter((b) => b.name && b.checked); }

  #many() {
    this.addEventListener('click', (e) => {
      const at = e.target;
      if (at.closest('[data-pf-open]')) this.#openMany();
      else if (at === this.#win || at.closest('[data-pf-close]')) this.#win.close();
      else if (at.closest('[data-pf-card]')) this.#lay(at.closest('[data-pf-card]').dataset.pfCard);
      else if (at.closest('[data-pf-apply]')) { this.#was = null; this.#showMany(); this.#win.close(); }
      else if (at.closest('[data-pf-clear]')) {
        for (const box of this.#boxes) { box.checked = false; box.indeterminate = false; }
        this.#count();
        this.dispatchEvent(new Event('change', { bubbles: true }));
      }
    });
    this.addEventListener('change', () => this.#count());
    this.addEventListener('keydown', (e) => this.#keyMany(e));
    this.#win.addEventListener('close', () => this.#closed());
  }

  #openMany() {
    this.#was = this.#boxes.map((b) => [b, b.checked, b.indeterminate]);
    this.#count();
    this.#win.showModal();
    const on = this.#ticked().find((b) => b.checkVisibility());
    on?.scrollIntoView({ block: 'center' });
    if (wide()) (this.#find ?? on ?? this.#boxes[0])?.focus({ preventScroll: true });
    else { this.#win.tabIndex = -1; this.#win.focus({ preventScroll: true }); }
  }

  #count() {
    const count = this.querySelector('[data-pf-count]'), none = this.querySelector('[data-pf-none]'), ticked = this.#ticked().length;
    count.textContent = ticked;
    if (none) { count.hidden = ticked === 0; none.hidden = ticked > 0; }
  }

  // closed without "apply": the boxes are as before; the field shows what will be sent
  #closed() {
    if (this.#was) {
      let changed = false;
      for (const [box, checked, partly] of this.#was) {
        changed ||= box.checked !== checked;
        box.checked = checked;
        box.indeterminate = partly;
      }
      this.#was = null;
      if (changed) this.dispatchEvent(new Event('change', { bubbles: true }));
    }
    const find = this.#find;
    if (find?.value) { find.value = ''; find.dispatchEvent(new Event('input', { bubbles: true })); }
    this.#showMany();
    this.querySelector('[data-pf-open]').focus();
  }

  // the field as the server writes it: three of the chosen rows, how many more, or the words for none
  #showMany() {
    const now = this.querySelector('.pf-now'), more = now.querySelector('.pf-more'), empty = now.querySelector('.pf-empty');
    const ticked = this.#ticked();
    for (const old of now.querySelectorAll('.pf-one')) old.remove();
    for (const box of ticked.slice(0, 3)) {
      const item = box.closest('.ck-item');
      const name = item.querySelector(':scope > label > .pf-name, :scope > details > summary > .pf-name');
      const row = name.parentElement;
      const over = item.parentElement.closest('.ck-item')?.querySelector(':scope > details > summary');
      const sign = row.dataset.pfBorrow !== undefined && over ? signOf(over) : signOf(row);
      const one = document.createElement('span');
      one.className = 'pf-one';
      if (item.classList.contains('ck-gone')) one.append(...[...now.querySelector('[data-pf-gone]').children].map((n) => n.cloneNode(true)));
      one.append(...[...sign, name].map((n) => n.cloneNode(true)));      // its sign (or its heading's) and name
      one.querySelector('.pf-sub')?.remove();
      unvalued(one);
      more.before(one);
    }
    more.textContent = '+' + Math.max(0, ticked.length - 3);
    more.hidden = ticked.length <= 3;
    empty.hidden = ticked.length > 0;
  }

  // arrows walk the boxes, Enter ticks one (in the search: the first hit) and never sends the form
  #keyMany(e) {
    const find = e.target.matches('[data-pf-find]'), box = e.target.matches('.ck-list input');
    if (!find && !box) return;
    if (e.key === 'Enter') {
      e.preventDefault();
      const q = fold(e.target.value.trim());
      if (box) e.target.click();
      else if (q) this.#boxes.find((b) => b.name && b.checkVisibility() && fold(b.closest('.ck-item').querySelector('.pf-name').textContent).includes(q))?.click();
      return;
    }
    if (e.key !== 'ArrowDown' && e.key !== 'ArrowUp') return;
    e.preventDefault();
    const seen = this.#boxes.filter((b) => b.checkVisibility()), next = find ? 0 : seen.indexOf(e.target) + (e.key === 'ArrowDown' ? 1 : -1);
    if (next < 0) this.#find?.focus(); else seen[next]?.focus();
  }

  // ---- a page of its own over the window: a new entry, or a change of one
  async #card(href, init) {
    if (!same(href)) return {};
    const answer = await fetch(href, { credentials: 'same-origin', ...init, headers: { ...ASK } });
    const to = answer.headers.get('X-Base-Location');
    if (answer.status === 204 && to) return { to };
    await styled(answer);
    const page = new DOMParser().parseFromString(await answer.text(), 'text/html');
    return { card: page.querySelector('dialog.sheet.as-page') };
  }

  #put(over, card) {
    over.className = card.className.replace('as-page', '') + ' blocking';
    over.replaceChildren(...[...inert(card).childNodes].map((n) => document.adoptNode(n)));
    // the page under it may have a form of the same id: this one is not mixed up with it
    for (const form of over.querySelectorAll('form[id]')) {
      const was = form.id;
      form.id = was + '-pf';
      for (const c of over.querySelectorAll('[form]')) if (c.getAttribute('form') === was) c.setAttribute('form', form.id);
    }
  }

  async #lay(href) {
    const got = await this.#card(href).catch(() => ({}));
    if (!got.card) { if (same(href)) location.assign(href); return; }
    const over = document.createElement('dialog');
    this.#put(over, got.card);
    over.addEventListener('click', async (e) => {
      const a = e.target.closest?.('a[href]');
      if (!a) return;
      e.preventDefault();
      if (a.closest('.sheet-head') || a.href === over.querySelector('.sheet-head a[href]')?.href) { over.close(); return; }
      const next = await this.#card(a.href).catch(() => ({}));
      if (next.card) this.#put(over, next.card); else location.assign(a.href);
    });
    over.addEventListener('submit', async (e) => {
      e.preventDefault();
      const form = e.target;
      if (form.hasAttribute('aria-busy')) return;
      form.setAttribute('aria-busy', 'true');
      const at = e.submitter?.hasAttribute('formaction') ? e.submitter.formAction : form.action;
      const done = await this.#card(at, { method: 'POST', body: new URLSearchParams(new FormData(form, e.submitter)) }).catch(() => ({}));
      form.removeAttribute('aria-busy');
      if (done.card) { this.#put(over, done.card); return; }
      if (!done.to) return;
      over.close();
      const made = new URL(done.to, location.href).searchParams.get('made');
      await (this.hasAttribute('data-pf-many') ? this.#againMany(made) : this.#again(made));
    });
    over.addEventListener('close', () => over.remove());
    document.body.append(over);
    over.showModal();
    if (wide()) over.querySelector('[autofocus], input:not([type=hidden])')?.focus();
  }

  // several: the rows as they are now; every box stays as it was, what was ticked and is not offered any more too, and a new one is ticked
  async #againMany(made) {
    const list = this.#win.querySelector('.ck-list');
    const answer = await fetch(this.dataset.pfSource, { credentials: 'same-origin', headers: { Accept: 'text/html' } });
    await styled(answer);
    const fresh = new DOMParser().parseFromString(await answer.text(), 'text/html').querySelector('.ck-list');
    if (!fresh) return;
    const now = new Map(this.#boxes.map((b) => [keyOf(b), [b.checked, b.indeterminate]]));
    const was = new Map(this.#was?.map(([b, checked, partly]) => [keyOf(b), [checked, partly]]));
    const open = new Set([...list.querySelectorAll('.ck-item:has(> details[open]) > label > input')].map(keyOf));
    const items = [...inert(fresh).children].map((n) => document.adoptNode(n));
    const tree = document.createElement('div');
    tree.append(...items);
    for (const box of tree.querySelectorAll('input:not([name])')) { const i = box.closest('.ck-item'); if (!i.querySelector('.ck-item')) i.remove(); }      // a row that posts nothing and holds nothing is not offered
    const inside = [...tree.querySelectorAll('input')];
    for (const box of inside) if (box.name) box.name = this.dataset.pfName;
    const offered = new Set(inside.map(keyOf));
    for (const old of this.#ticked().filter((b) => !offered.has(b.value))) {      // back under its heading, at the end
      const item = old.closest('.ck-item'), head = item.parentElement.closest('.ck-item');
      if (item.querySelector('.ck-item')) continue;
      const under = head && inside.find((b) => keyOf(b) === keyOf(head.querySelector(':scope > label > input')))?.closest('.ck-item');
      (under?.querySelector(':scope > details > .ck-rows') ?? tree).append(item);
    }
    list.replaceChildren(...tree.children);
    for (const box of this.#boxes) {
      [box.checked, box.indeterminate] = now.get(keyOf(box)) ?? [false, false];
      box.classList.remove('ck-part');
      const fold = box.closest('.ck-item').querySelector(':scope > details');
      if (fold && open.has(keyOf(box))) fold.open = true;
    }
    if (this.#was) this.#was = this.#boxes.map((b) => [b, ...(was.get(keyOf(b)) ?? [false, false])]);
    if (this.#find) { this.#find.value = ''; this.#find.dispatchEvent(new Event('input', { bubbles: true })); }
    const box = this.#boxes.find((b) => b.name && b.value === made);
    if (!box) { this.#count(); return; }
    box.checked = true;
    for (let d = box.closest('details'); d; d = d.parentElement.closest('details')) d.open = true;
    box.dispatchEvent(new Event('change', { bubbles: true }));       // the headings over it and the count
    box.closest('.ck-row').scrollIntoView({ block: 'center' });
  }

  // the rows as they are now; what was chosen stays, a new one is chosen
  async #again(made) {
    const list = this.#list, name = list.querySelector('input').name, chosen = list.querySelector('input:checked')?.value ?? '';
    const answer = await fetch(list.dataset.pfSource, { credentials: 'same-origin', headers: { Accept: 'text/html' } });
    await styled(answer);
    const fresh = new DOMParser().parseFromString(await answer.text(), 'text/html').querySelector('.pf-list');
    if (!fresh) return;
    for (const input of fresh.querySelectorAll('input')) { input.name = name; input.checked = false; }
    const idOf = (d) => d.closest('.pf-item').querySelector('.pf-row').dataset.id;
    const open = new Set([...list.querySelectorAll('details[open]')].map(idOf));
    for (const d of fresh.querySelectorAll('details')) d.open = open.has(idOf(d));
    for (const old of list.querySelectorAll(':scope > .pf-item:not(.pf-none)')) old.remove();
    list.append(...[...inert(fresh).children].filter((n) => !n.matches('.pf-none')).map((n) => document.adoptNode(n)));
    if (this.#find) this.#find.value = '';
    this.#narrow('');
    const inputs = this.#inputs();
    const now = inputs.find((i) => i.value === (made ?? chosen)) ?? (this.#win ? inputs[0] : null);
    if (!now) return;
    now.checked = this.#win !== null;
    for (let d = now.closest('details'); d; d = d.parentElement.closest('details')) d.open = true;
    now.closest('.pf-row').scrollIntoView({ block: 'center' });
    if (this.#win) { this.#show(); this.dispatchEvent(new Event('change', { bubbles: true })); } else now.focus();
  }
}

customElements.define('b-choose', BChoose);
