// <b-notify data-stream data-toast>: the notifications of the shell (decision 399, SHELL-05). The server wrote the bells with their numbers, the page of the notifications and the line in the centre of the desk, so without this script
// the page is that state and the count is current at the next page. With it the element follows the person's live stream (stream.js: one connection per address) for the event "notify" whose data is {"id":n,"unread":m}: it keeps the
// numbers of the bells current, asks the base's part for the toast of the new notification (the marker header, this origin only) and shows it in its own region, and refills the centre (data-src, the list the page shows) when it is open
// and when it opens. Everything shown is markup the server wrote, put in by the one fragment function (SEC-05); no text of a person is made here.
import { fragment } from './dom.js';
import { subscribe, framed } from './stream.js';

const LIMIT_MS = 15000;
const MOST_TOASTS = 3;          // more at once would cover the page; the older ones are taken away first
const SHOWN_MS = 7000;
const SHOWN_WITH_LINK_MS = 12000;

class BNotify extends HTMLElement {
  #off = null;
  #offActivity = null;
  #run = new Set();
  #panel = null;
  #panelRun = null;
  #seen = 0;

  connectedCallback() {
    // a page in a window of the desk opens no bell stream: the desk's own page shows the notices and the ring (a stream per window ran into the limit of streams per person)
    if (!framed()) {
      this.#off = subscribe(this.dataset.stream, 'notify', this.#told);
      this.#offActivity = subscribe(this.dataset.stream, 'activity', this.#activity);
    }
    const body = document.querySelector('.notice-panel[data-src]');
    this.#panel = body?.closest('[popover]') ?? null;
    this.#panel?.addEventListener('toggle', this.#toggled);
    this.#panel?.addEventListener('submit', this.#submit);
  }

  disconnectedCallback() {
    if (this.#off) { this.#off(); this.#off = null; }
    if (this.#offActivity) { this.#offActivity(); this.#offActivity = null; }
    for (const control of this.#run) control.abort();
    this.#run.clear();
    this.#panelRun?.abort();
    this.#panel?.removeEventListener('toggle', this.#toggled);
    this.#panel?.removeEventListener('submit', this.#submit);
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

  // what the app runs (decision 775): data is [{"l":"Update Calendar","p":40}], {p} left out when not known, [] when nothing runs. The ring of the person button, its name and the lines of the person menus follow it, in the markup
  // ActivityRing.cs writes (keep both in step). Labels are put in as text.
  #activity = (data) => {
    let list;
    try { list = JSON.parse(data); } catch { return; }
    if (!Array.isArray(list)) return;
    list = list.filter((a) => a && typeof a.l === 'string').map((a) => ({ l: a.l, p: Number.isFinite(a.p) ? Math.min(100, Math.max(0, Math.round(a.p))) : null }));
    const say = list.map((a) => (a.p === null ? a.l : `${a.l}, ${a.p} %`)).join('; ');
    const known = list.length > 0 && list.every((a) => a.p !== null);
    const arc = known ? Math.round(list.reduce((sum, a) => sum + a.p, 0) / list.length) : 25;
    // the ring: around the avatar of each person button and row, and on the "⋮" button of a phone
    for (const host of document.querySelectorAll('.person .avatar, .person-button .avatar, .head-more-menu .menu-item .avatar, .head-more')) {
      host.querySelector(':scope > .act-ring')?.remove();
      if (list.length > 0) host.append(this.#ring(known, arc));
    }
    // the name and tooltip of the buttons: the idle name is kept the first time it changes
    for (const button of document.querySelectorAll('.person, .person-button, .head-more')) {
      button.dataset.idleName ??= button.getAttribute('aria-label') ?? '';
      if (list.length > 0) { const name = `${button.dataset.idleName}: ${say}`; button.setAttribute('aria-label', name); button.setAttribute('title', name); }
      else {
        button.setAttribute('aria-label', button.dataset.idleName);
        if (button.matches('.head-more')) button.setAttribute('title', button.dataset.idleName); else button.removeAttribute('title');
      }
    }
    // the lines on top of the person menus
    for (const menu of document.querySelectorAll('.foot-menu, .head-more-menu')) {
      menu.querySelector(':scope > .act-list')?.remove();
      if (list.length === 0) continue;
      const box = document.createElement('div');
      box.className = 'act-list';
      box.setAttribute('role', 'group');
      for (const a of list) {
        const row = document.createElement('div');
        row.className = 'act-row';
        const name = document.createElement('span');
        name.className = 'act-name';
        name.textContent = a.l;
        row.append(name);
        if (a.p !== null) { const pct = document.createElement('span'); pct.className = 'act-pct'; pct.textContent = `${a.p} %`; row.append(pct); }
        box.append(row);
      }
      const line = document.createElement('div');
      line.className = 'menu-sep';
      line.setAttribute('role', 'separator');
      box.append(line);
      menu.prepend(box);
    }
  };

  #ring(known, arc) {
    const svg = 'http://www.w3.org/2000/svg';
    const ring = document.createElementNS(svg, 'svg');
    ring.setAttribute('class', known ? 'act-ring' : 'act-ring act-spin');
    ring.setAttribute('viewBox', '0 0 40 40');
    ring.setAttribute('aria-hidden', 'true');
    ring.setAttribute('focusable', 'false');
    for (const [kind, extra] of [['act-track', null], ['act-arc', arc]]) {
      const circle = document.createElementNS(svg, 'circle');
      circle.setAttribute('class', kind);
      circle.setAttribute('cx', '20'); circle.setAttribute('cy', '20'); circle.setAttribute('r', '18.5');
      if (extra !== null) { circle.setAttribute('pathLength', '100'); circle.setAttribute('stroke-dasharray', `${extra} 100`); }
      ring.append(circle);
    }
    return ring;
  }

  // every bell of the page shows the same number: the badge that is there changes, one that is missing is made (inside the bell's own box), one at 0 goes
  #counts(unread) {
    const text = unread > 99 ? '99+' : String(unread);
    for (const bell of document.querySelectorAll('a.bell, .d-rel, .person-button, .notif-line')) {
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

  // mark as read, dismiss, read all and clear in the panel (K11): the form is sent here and the list is asked for again, so the page does not reload and the panel stays open (a form without script posts as ever)
  #submit = async (e) => {
    const form = e.target;
    if (!(form instanceof HTMLFormElement) || form.method !== 'post') return;
    const address = new URL(form.action, location.href);
    if (address.origin !== location.origin) return;
    e.preventDefault();
    const body = this.#panel?.querySelector('.notice-panel[data-src]');
    body?.setAttribute('aria-busy', 'true');
    try {
      await fetch(address, { method: 'POST', body: new URLSearchParams(new FormData(form)), credentials: 'same-origin', redirect: 'manual', signal: AbortSignal.timeout(LIMIT_MS) });
    } catch {
      // the list is asked for again either way: it shows what is true
    }
    await this.#fill();
  };

  // the centre: the list the page shows, grouped by app, replaces the line the server wrote; the forms in it post to the page and come back here (next)
  async #fill() {
    const body = this.#panel?.querySelector('.notice-panel[data-src]');
    if (!body) return;
    this.#panelRun?.abort();
    const control = new AbortController();
    this.#panelRun = control;
    // the loading sign shows only while there is no list yet (a refill keeps the list that is shown)
    const loading = body.querySelector('.notice-loading');
    if (loading && !body.querySelector('.notice-list')) loading.hidden = false;
    try {
      const markup = await this.#get(body.dataset.src, null, control);
      if (markup === null || this.#panelRun !== control) return;
      body.replaceChildren(fragment(markup));
      this.#counts(body.querySelectorAll('.notice-item.unread').length);
    } catch {
      // a failed ask keeps what is shown: the link under it leads to the page
    } finally {
      if (this.#panelRun === control) { this.#panelRun = null; body.removeAttribute('aria-busy'); const sign = body.querySelector('.notice-loading'); if (sign) sign.hidden = true; }
    }
  }
}

customElements.define('b-notify', BNotify);
