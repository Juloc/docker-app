// <b-days>: what the day list of the base does with script (CODE-06). Without it the list is plain markup: days, rows (links), real "Earlier" and "Later" links, a check box in every row.
//  1. The earlier days load in place when the end of the list comes near (and on a click on "Earlier"), the later ones on a click on "Later": the link's data-part is a Part of this server that answers
//     days as a fragment; they are put in through the one fragment function and the reader's place is kept. A failure leaves the real link, which still works.
//  2. Choosing several rows (as <b-table>): the check boxes are hidden until "Select" is pressed; a bar shows how many are chosen and holds copies of the bulk buttons; Escape or "Done" ends it. The action is a
//     normal form POST: this script sends nothing but the request for more days.
//  3. The band of the day that is stuck under the top bar gets the glass look (class stuck).
// The words (the count, "Done", the labels) come from data- attributes written by the server.
import { fragment, h, icon, styled, word } from './dom.js';

const LIMIT_MS = 20000;

class BDays extends HTMLElement {
  #bar = null;
  #text = null;
  #select = null;
  #label = '';
  #watch = null;
  #busy = false;
  #frame = 0;
  #onScroll = () => { if (!this.#frame) this.#frame = requestAnimationFrame(() => this.#look()); };
  #onKey = (e) => {
    if (e.key !== 'Escape' || e.defaultPrevented || e.target.closest?.('.dd-list, .menu')) return;
    this.#setSelecting(false);
  };
  #onClick = (e) => this.#click(e);
  #onOuter = (e) => {
    const button = e.target.closest?.('[data-select-for]');
    if (!button || button.dataset.selectFor !== this.id) return;
    if (!this.#select) { this.#select = button; this.#label = button.textContent; }
    this.#setSelecting(!this.classList.contains('selecting'));
  };
  #onChange = (e) => { if (e.target.matches('input.t-check')) this.#changed(); };

  connectedCallback() {
    this.addEventListener('click', this.#onClick);
    this.addEventListener('change', this.#onChange);
    if (this.classList.contains('has-select')) {
      this.#select = this.querySelector('[data-select]');
      if (this.#select) {
        this.#label = this.#select.textContent;
        this.#select.addEventListener('click', () => this.#setSelecting(!this.classList.contains('selecting')));
      } else if (this.id) {
        // the list's own button is left out: the page's action bar holds a button that names this list (data-select-for), which may stand before or after it in the page, so it is found at the click
        document.addEventListener('click', this.#onOuter);
      }
    }
    if (typeof IntersectionObserver === 'function') {      // the margin is below only: an end that lies above the reader (they arrived further down) is not loaded, so nothing moves under them
      this.#watch = new IntersectionObserver((entries) => {
        for (const entry of entries) if (entry.isIntersecting) this.#more(entry.target.querySelector('a[data-part]'));
      }, { rootMargin: '0px 0px 900px 0px' });
      this.#observe();
    }
    addEventListener('scroll', this.#onScroll, { passive: true });
    addEventListener('resize', this.#onScroll);
    this.#onScroll();
  }

  disconnectedCallback() {
    this.removeEventListener('click', this.#onClick);
    this.removeEventListener('change', this.#onChange);
    document.removeEventListener('click', this.#onOuter);
    document.removeEventListener('keydown', this.#onKey);
    removeEventListener('scroll', this.#onScroll);
    removeEventListener('resize', this.#onScroll);
    if (this.#watch) { this.#watch.disconnect(); this.#watch = null; }
    if (this.#frame) { cancelAnimationFrame(this.#frame); this.#frame = 0; }
    this.#closeBar();
  }

  #observe() {
    const edge = this.querySelector('.day-earlier');
    if (edge && this.#watch && edge.querySelector('a[data-part]')) this.#watch.observe(edge);
  }

  #days() { return this.querySelector('.day-days'); }
  #boxes() { return [...this.querySelectorAll('input.t-check')]; }

  /* ---- the band that sticks ---- */
  #look() {
    this.#frame = 0;
    for (const head of this.querySelectorAll('.day-head')) {
      const top = Number.parseFloat(getComputedStyle(head).top) || 0;
      const r = head.parentElement.getBoundingClientRect();
      head.classList.toggle('stuck', r.top < top - 0.5 && r.bottom > top + head.offsetHeight);
    }
  }

  /* ---- more days in place ---- */
  #click(e) {
    const more = e.target.closest('a[data-part]');
    if (more && this.contains(more)) {
      if (e.ctrlKey || e.metaKey || e.shiftKey || e.button) return;              // a new tab or window: the real link
      e.preventDefault();
      this.#more(more, true);
      return;
    }
    const row = e.target.closest('.day-row');
    if (!row || !this.classList.contains('selecting')) return;
    const box = row.closest('li')?.querySelector('input.t-check');
    if (!box) return;                                                             // a row that cannot be chosen is only a link
    e.preventDefault();                                                           // while choosing, a click on a row chooses it and does not leave the page
    box.checked = !box.checked;
    this.#changed();
  }

  async #more(link, fallback = false) {
    if (!link || this.#busy || !link.isConnected) return;
    const later = link.closest('.day-later') !== null;
    this.#busy = true;
    this.setAttribute('aria-busy', 'true');
    try {
      const address = new URL(link.dataset.part, location.href);
      if (address.origin !== location.origin) throw new Error('days come from this server only');
      const answer = await fetch(address, {
        credentials: 'same-origin',
        headers: { 'X-Base-Part': '1', Accept: 'text/html' },
        signal: AbortSignal.timeout(LIMIT_MS),
      });
      if (!answer.ok) throw new Error('status ' + answer.status);
      await styled(answer);
      const piece = fragment(await answer.text());
      if (!this.isConnected) return;
      this.#put(piece, later);
    } catch {
      if (this.#watch) this.#watch.disconnect();                                  // no more asking by itself; the real link is still there
      if (fallback && link.isConnected) location.assign(link.href);              // a click that could not be served in place goes to the page
    } finally {
      this.#busy = false;
      this.removeAttribute('aria-busy');
    }
  }

  #put(piece, later) {
    const days = this.#days();
    const sections = [...piece.querySelectorAll('section.day')];
    const edgeName = later ? '.day-later' : '.day-earlier';
    const edge = this.querySelector(edgeName);
    const next = piece.querySelector(edgeName);
    // a day that is split between two pages stays one section: its rows join the section that stands (the server should cut at the end of a day)
    const touching = later ? days.firstElementChild : days.lastElementChild;
    const first = later ? sections[sections.length - 1] : sections[0];
    if (touching && first && touching.dataset.day === first.dataset.day) {
      const rows = [...first.querySelectorAll('li.day-item')];
      const list = touching.querySelector('.day-rows');
      if (later) list.prepend(...rows); else list.append(...rows);
      sections.splice(sections.indexOf(first), 1);
    }
    const change = () => {
      if (later) days.prepend(...sections); else days.append(...sections);
      if (edge && next) edge.replaceWith(next); else if (edge) edge.remove();
    };
    if (later) this.#keepPlace(change); else change();
    if (!later) this.#observe();
    this.#onScroll();
  }

  // what the person reads stays where it is when rows come in above it
  #keepPlace(change) {
    const line = Number.parseFloat(getComputedStyle(this).getPropertyValue('--day-top')) || 0;
    let anchor = null;
    for (const item of this.querySelectorAll('.day-item')) {
      if (item.getBoundingClientRect().bottom > line) { anchor = item; break; }
    }
    const before = anchor ? anchor.getBoundingClientRect().top : 0;
    change();
    if (anchor && anchor.isConnected) {
      const shift = anchor.getBoundingClientRect().top - before;
      if (shift) window.scrollBy(0, shift);
    }
  }

  /* ---- choosing several rows ---- */
  #setSelecting(on) {
    if (!this.#select || this.classList.contains('selecting') === on) return;
    this.classList.toggle('selecting', on);
    this.#select.textContent = on ? word(this, 'done') : this.#label;
    this.#select.setAttribute('aria-pressed', String(on));
    if (on) document.addEventListener('keydown', this.#onKey);
    else {
      document.removeEventListener('keydown', this.#onKey);
      for (const box of this.#boxes()) box.checked = false;
      this.#changed();
    }
  }

  #changed() {
    const boxes = this.#boxes(), n = boxes.filter((b) => b.checked).length;
    for (const box of boxes) box.closest('li').classList.toggle('selected', box.checked);
    if (n === 0) { this.#closeBar(); return; }
    if (!this.#bar) this.#openBar();
    this.#text.textContent = word(this, 'selected').replace('{n}', String(n));
  }

  #openBar() {
    this.#text = h('span', { class: 'selection-bar-text', 'aria-live': 'polite' });
    const clear = h('button', { class: 'btn icon-only', type: 'button', 'aria-label': word(this, 'clear'), title: word(this, 'clear') }, icon(this, 'x'));
    clear.addEventListener('click', () => this.#setSelecting(false));
    // the bar holds copies of the bulk buttons: they keep their form, name and value, so pressing one sends the form beside the list
    const actions = [...this.querySelectorAll('.day-bulk button')].map((b) => b.cloneNode(true));
    this.#bar = h('div', { class: 'selection-bar', role: 'region' }, this.#text, ...actions, clear);
    document.body.append(this.#bar);
  }

  #closeBar() {
    if (this.#bar) { this.#bar.remove(); this.#bar = null; this.#text = null; }
  }
}

customElements.define('b-days', BDays);
