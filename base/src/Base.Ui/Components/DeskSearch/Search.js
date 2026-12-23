// <b-search data-src="/desk/search/results">: the panel of the search of the desk (decision 398, SHELL-03). The server writes the field (a GET form that leads to the search page), the room for the results and a link to
// all of them; this script only makes it quicker: it types live against the part of the search (the groups, written by the server, put in by the one fragment(), SEC-05), Enter on a field opens the first hit, the arrow keys
// walk the hits, and Ctrl or Cmd with K opens the panel from anywhere on the page. Without it Enter in the field goes to the page of the search. No text of its own: every word is the server's.
import { fragment, styled } from './dom.js';

const WAIT = 160;               // ms of quiet after a key before the part is asked
const LIMIT_MS = 8000;

class BSearch extends HTMLElement {
  #timer = 0;
  #run = null;
  #panel = null;
  #field = null;

  connectedCallback() {
    this.#panel = this.closest('[popover]');
    this.#field = this.querySelector('input[type="search"]');
    if (!this.#field || !this.dataset.src) return;
    this.#field.addEventListener('input', this.#typed);
    this.addEventListener('keydown', this.#keys);
    this.querySelector('form')?.addEventListener('submit', this.#submit);
    this.#panel?.addEventListener('toggle', this.#toggled);
    document.addEventListener('keydown', this.#shortcut);
  }

  disconnectedCallback() {
    clearTimeout(this.#timer);
    this.#run?.abort();
    this.#field?.removeEventListener('input', this.#typed);
    this.removeEventListener('keydown', this.#keys);
    this.querySelector('form')?.removeEventListener('submit', this.#submit);
    this.#panel?.removeEventListener('toggle', this.#toggled);
    document.removeEventListener('keydown', this.#shortcut);
  }

  get #links() { return [...this.querySelectorAll('.search-results a.row')]; }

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
      this.dataset.asked = words;
    } catch {
      // a failed or stopped ask keeps what is shown: the form still leads to the page of the search
    } finally {
      if (this.#run === control) this.#run = null;
    }
  }
}

customElements.define('b-search', BSearch);
