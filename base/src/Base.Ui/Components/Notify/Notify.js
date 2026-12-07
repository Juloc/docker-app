// <b-notify data-stream data-toast>: the notifications of the shell (decision 399, SHELL-05). The server wrote the bells with their numbers, the page of the notifications and the line in the centre of the desk, so without this script
// the page is that state and the count is current at the next page. With it the element follows the person's live stream (stream.js: one connection per address) for the event "notify" whose data is {"id":n,"unread":m}: it keeps the
// numbers of the bells current, asks the base's part for the toast of the new notification (the marker header, this origin only) and shows it in its own region, and refills the centre (data-src, the list the page shows) when it is open
// and when it opens. Everything shown is markup the server wrote, put in by the one fragment function (SEC-05); no text of a person is made here.
import { fragment } from './dom.js';
import { subscribe } from './stream.js';

const LIMIT_MS = 15000;
const MOST_TOASTS = 3;          // more at once would cover the page; the older ones are taken away first
const SHOWN_MS = 7000;
const SHOWN_WITH_LINK_MS = 12000;

class BNotify extends HTMLElement {
  #off = null;
  #run = new Set();
  #panel = null;
  #panelRun = null;
  #seen = 0;

  connectedCallback() {
    this.#off = subscribe(this.dataset.stream, 'notify', this.#told);
    const body = document.querySelector('.notice-panel[data-src]');
    this.#panel = body?.closest('[popover]') ?? null;
    this.#panel?.addEventListener('toggle', this.#toggled);
  }

  disconnectedCallback() {
    if (this.#off) { this.#off(); this.#off = null; }
    for (const control of this.#run) control.abort();
    this.#run.clear();
    this.#panelRun?.abort();
    this.#panel?.removeEventListener('toggle', this.#toggled);
  }

  #told = (data) => {
    let event;
    try { event = JSON.parse(data); } catch { return; }
    if (!Number.isSafeInteger(event?.id) || !Number.isSafeInteger(event?.unread)) return;
    this.#counts(event.unread);
    if (this.#panel?.matches(':popover-open')) this.#fill();
    else if (event.id > this.#seen) this.#toast(event.id);
    this.#seen = Math.max(this.#seen, event.id);
  };

  // every bell of the page shows the same number: the badge that is there changes, one that is missing is made (inside the bell's own box), one at 0 goes
  #counts(unread) {
    const text = unread > 99 ? '99+' : String(unread);
    for (const bell of document.querySelectorAll('a.bell, .d-rel')) {
      let badge = bell.querySelector('[data-bell="count"]');
      if (unread <= 0) { badge?.remove(); continue; }
      if (!badge) {
        badge = document.createElement('span');
        badge.className = bell.matches('.d-rel') ? 'd-cnt' : 'bell-count';
        badge.dataset.bell = 'count';
        bell.append(badge);
      }
      const label = badge.querySelector('.sr-only');
      badge.textContent = text;
      if (label) badge.append(label);
    }
  }

  async #get(path, id, control) {
    const address = new URL(path, location.href);
    if (address.origin !== location.origin) return null;           // a part comes from this server only
    if (id !== null) address.searchParams.set('id', String(id));
    else address.searchParams.set('next', location.pathname + location.search);
    const answer = await fetch(address, {
      credentials: 'same-origin',
      headers: { 'X-Base-Part': '1', Accept: 'text/html' },
      signal: AbortSignal.any([control.signal, AbortSignal.timeout(LIMIT_MS)]),
    });
    return answer.ok ? answer.text() : null;
  }

  async #toast(id) {
    const control = new AbortController();
    this.#run.add(control);
    try {
      const markup = await this.#get(this.dataset.toast, id, control);
      if (markup === null) return;
      const piece = fragment(markup);
      const toast = piece.firstElementChild;
      if (!toast) return;
      while (this.children.length >= MOST_TOASTS) this.firstElementChild.remove();
      this.append(piece);
      setTimeout(() => toast.remove(), toast.querySelector('a') ? SHOWN_WITH_LINK_MS : SHOWN_MS);
    } catch {
      // a toast that fails is only a toast that is missing: the bell has the number and the page has the line
    } finally {
      this.#run.delete(control);
    }
  }

  #toggled = (e) => {
    if (e.newState === 'open') this.#fill();
    else this.#panelRun?.abort();
  };

  // the centre: the list the page shows, grouped by app, replaces the line the server wrote; the forms in it post to the page and come back here (next)
  async #fill() {
    const body = this.#panel?.querySelector('.notice-panel[data-src]');
    if (!body) return;
    this.#panelRun?.abort();
    const control = new AbortController();
    this.#panelRun = control;
    try {
      const markup = await this.#get(body.dataset.src, null, control);
      if (markup === null || this.#panelRun !== control) return;
      body.replaceChildren(fragment(markup));
    } catch {
      // a failed ask keeps what is shown: the link under it leads to the page
    } finally {
      if (this.#panelRun === control) this.#panelRun = null;
    }
  }
}

customElements.define('b-notify', BNotify);
