// <b-search data-src="/desk/search/results">: the panel of the search of the desk (decision 398, SHELL-03). The server writes the field (a GET form that leads to the search page), the room for the results and a link to
// all of them. The same element under the search field of a FilterBar (data-field, decision 1181): the field is the bar's own, the list opens under it and the empty field shows the last searches of this list (localStorage, cleared at
// sign-out and for another person like all of it, Person.first.js). This script only makes it quicker: it types live against the part of the search (the groups, written by the server, put in by the one fragment(), SEC-05), Enter on a field opens the first hit, the arrow keys
// walk the hits, and Ctrl or Cmd with K opens the panel from anywhere on the page. Without it Enter in the field goes to the page of the search. No text of its own: every word is the server's.
import { fragment, styled } from './dom.js';

const WAIT = 150;               // ms of quiet after a key before the part is asked
const LIMIT_MS = 8000;
const KEPT = 5;                  // last searches of a list

class BSearch extends HTMLElement {
  #timer = 0;
  #run = null;
  #panel = null;
  #field = null;

  #events = null;

  connectedCallback() {
    if (this.dataset.field !== undefined) { this.#wire(); return; }
    this.#panel = this.closest('[popover]');
    this.#field = this.querySelector('input[type="search"]');
    if (!this.#field || !this.dataset.src) return;
    this.#field.addEventListener('input', this.#typed);
    this.addEventListener('keydown', this.#keys);
    this.querySelector('form')?.addEventListener('submit', this.#submit);
    this.#panel?.addEventListener('toggle', this.#toggled);
    document.addEventListener('keydown', this.#shortcut);
  }

  // under a list's search field: the element stands beside the field, in the same box
  #wire() {
    const root = this.parentElement, form = this.closest('form');
    this.#field = root?.querySelector('input[type="search"]');
    if (!this.#field || !form || !this.dataset.src) return;
    this.#events = new AbortController();
    const on = (target, type, fn, capture = false) => target.addEventListener(type, fn, { signal: this.#events.signal, capture });
    on(this.#field, 'input', this.#typed);
    on(this.#field, 'focus', (e) => { if (!root.contains(e.relatedTarget) && !this.#field.value.trim()) this.#last(); });
    on(this.#field, 'click', () => { if (this.#box.hidden && !this.#field.value.trim()) this.#last(); });
    on(root, 'focusout', (e) => { if (!root.contains(e.relatedTarget)) this.#hide(); });
    on(this, 'mousedown', (e) => e.preventDefault());          // a press on a line keeps the field's focus, so the list stays until the click
    on(this, 'click', (e) => this.#forget(e));
    on(root, 'keydown', (e) => {
      if (e.key === 'Escape' && !this.#box.hidden && this.#box.childElementCount) {
        e.preventDefault();
        e.stopPropagation();
        this.#field.focus();
        this.#hide();
      } else this.#keys(e);
    });
    on(form, 'submit', () => { const words = this.#field.value.trim(); if (words) this.#keep([words, ...this.#kept().filter((w) => w !== words)]); });
  }

  get #box() { return this.querySelector('.search-results'); }

  #hide() {
    clearTimeout(this.#timer);
    this.#run?.abort();
    this.#box.hidden = true;
  }

  get #store() { return 'base.searches:' + new URL(this.closest('form').getAttribute('action'), location.href).pathname; }

  #kept() {
    try { return JSON.parse(localStorage.getItem(this.#store) || '[]').filter((w) => typeof w === 'string').slice(0, KEPT); } catch { return []; }
  }

  #keep(words) {
    try { localStorage.setItem(this.#store, JSON.stringify(words.slice(0, KEPT))); } catch { /* storage is off: nothing is kept */ }
  }

  // the empty field: the last searches, each a link to the list with it and the filters that are on
  #last() {
    this.#run?.abort();
    const words = this.#kept(), box = this.#box, form = this.closest('form');
    box.replaceChildren();
    box.hidden = !words.length;
    if (!words.length) return;
    const group = this.querySelector('template').content.firstElementChild.cloneNode(true);
    const line = group.querySelector('li'), list = line.parentElement;
    line.remove();
    for (const w of words) {
      const li = line.cloneNode(true);
      const to = new URL(form.getAttribute('action'), location.href);
      to.search = String(new URLSearchParams(new FormData(form)));
      to.searchParams.set(this.#field.name, w);
      li.querySelector('a').href = to.pathname + to.search + to.hash;
      li.querySelector('.rn').textContent = w;
      li.querySelector('button').value = w;
      list.append(li);
    }
    box.append(group);
  }

  #forget(e) {
    const key = e.target.closest('.fb-forget');
    if (!key) return;
    this.#keep(this.#kept().filter((w) => w !== key.value));
    this.#field.focus();
    this.#last();
  }

  disconnectedCallback() {
    this.#events?.abort();
    clearTimeout(this.#timer);
    this.#run?.abort();
    this.#field?.removeEventListener('input', this.#typed);
    this.removeEventListener('keydown', this.#keys);
    this.querySelector('form')?.removeEventListener('submit', this.#submit);
    this.#panel?.removeEventListener('toggle', this.#toggled);
    document.removeEventListener('keydown', this.#shortcut);
  }

  get #links() { return [...this.querySelectorAll('.search-results:not([hidden]) a.row')]; }

  // Ctrl or Cmd with K: open the panel and put the cursor in the field (it never steals a key from the person who is typing in a field of another kind: the shortcut is the browser's own convention, so it is always taken)
  #shortcut = (e) => {
    if (!(e.ctrlKey || e.metaKey) || e.altKey || e.shiftKey || e.key.toLowerCase() !== 'k') return;
    e.preventDefault();
    if (this.#panel && !this.#panel.matches(':popover-open')) this.#panel.showPopover();
    this.#focus();
  };

  #focus() { this.#field.focus(); this.#field.select(); }

  #toggled = (e) => {
    if (e.newState === 'open') this.#focus();
    else { clearTimeout(this.#timer); this.#run?.abort(); }
  };

  #typed = () => {
    clearTimeout(this.#timer);
    if (this.dataset.field !== undefined && !this.#field.value.trim()) { this.#last(); return; }
    this.#timer = setTimeout(() => this.#ask(), WAIT);
  };

  // Enter opens the first hit when there is one for what stands in the field; else the form goes on to the page of the search
  #submit = (e) => {
    const first = this.#links[0];
    if (first && this.dataset.asked === this.#field.value.trim()) { e.preventDefault(); first.click(); }
  };

  #keys = (e) => {
    const links = this.#links;
    if (e.key === 'ArrowDown' && links.length) {
      e.preventDefault();
      const at = links.indexOf(document.activeElement);
      links[Math.min(at + 1, links.length - 1)].focus();
    } else if (e.key === 'ArrowUp' && links.includes(document.activeElement)) {
      e.preventDefault();
      const at = links.indexOf(document.activeElement);
      if (at === 0) this.#focus(); else links[at - 1].focus();
    }
  };

  async #ask() {
    const words = this.#field.value.trim();
    this.#run?.abort();
    const control = new AbortController();
    this.#run = control;
    try {
      const address = new URL(this.dataset.src, location.href);
      if (address.origin !== location.origin) return;           // a part comes from this server only
      address.searchParams.set('q', words);
      const answer = await fetch(address, {
        credentials: 'same-origin',
        headers: { 'X-Base-Part': '1', Accept: 'text/html' },
        signal: AbortSignal.any([control.signal, AbortSignal.timeout(LIMIT_MS)]),
      });
      if (!answer.ok || this.#run !== control) return;
      await styled(answer);
      const markup = await answer.text();
      if (this.#run !== control) return;
      this.querySelector('.search-results')?.replaceWith(fragment(markup));
      if (this.dataset.field !== undefined && !this.parentElement.contains(document.activeElement)) this.#box.hidden = true;
      this.dataset.asked = words;
    } catch {
      // a failed or stopped ask keeps what is shown: the form still leads to the page of the search
    } finally {
      if (this.#run === control) this.#run = null;
    }
  }
}

customElements.define('b-search', BSearch);
