// <b-notify data-stream data-toast>: the notifications of the shell (decision 399, SHELL-05). The server wrote the bells with their numbers, the page of the notifications and the line in the centre of the desk, so without this script
// the page is that state and the count is current at the next page. With it the element follows the person's live stream (stream.js: one connection per address) for the event "notify" whose data is {"id":n,"unread":m}: it keeps the
// numbers of the bells current, asks the base's part for the toast of the new notification (the marker header, this origin only) and shows it in its own region, and refills the centre (data-src, the list the page shows) when it is open
// and when it opens. The event "menu" (no data) says that the numbers of the menu changed (decision 1040): the badges are asked of the base's part once for a burst, not while the page is hidden. Everything shown is markup the server wrote, put in by the one fragment function (SEC-05); no text of a person is made here.
import { fragment, styled, methodOf } from './dom.js';
import { subscribe, framed } from './stream.js';
import { syncMenuBadges } from './menu-badges.js';
import { gathered } from './MenuCountsPlan.js';

const LIMIT_MS = 15000;
const MOST_TOASTS = 3;          // more at once would cover the page; the older ones are taken away first
const SHOWN_MS = 7000;
const SHOWN_WITH_LINK_MS = 12000;
const SHOWN_WITH_ANSWERS_MS = 21000;
const AGAIN_MS = 2000;          // a toast under the pointer or with the focus stays, and an error until it is closed

class BNotify extends HTMLElement {
  #off = null;
  #offActivity = null;
  #offMenu = null;
  #menu = null;
  #menuRun = null;
  #run = new Set();
  #panel = null;
  #panelRun = null;
  #seen = 0;
  #timer = 0;
  #profileRun = null;

  connectedCallback() {
    // a page in a window of the desk opens no bell stream: the desk's own page shows the notices and the ring (a stream per window ran into the limit of streams per person)
    if (!framed()) {
      this.#off = subscribe(this.dataset.stream, 'notify', this.#told);
      this.#offActivity = subscribe(this.dataset.stream, 'activity', this.#changed);
      this.#menu = gathered({ run: () => this.#badges(), hidden: () => document.hidden, later: (fn, ms) => setTimeout(fn, ms), cancel: (timer) => clearTimeout(timer), random: Math.random });
      this.#offMenu = subscribe(this.dataset.stream, 'menu', this.#menu.signal);
      document.addEventListener('visibilitychange', this.#menu.shown);
    } else if (document.querySelector('[data-np="tray"]')) {
      // the page of the notifications in a window follows as the bells follow (through the desk's one connection, decision 1055): only its list is asked for again, when something changed
      this.#off = subscribe(this.dataset.stream, 'notify', this.#listChanged);
    }
    this.addEventListener('submit', this.#submit);        // the buttons of a toast
    document.addEventListener('click', this.#card);
    const body = document.querySelector('.notice-panel[data-src]');
    this.#panel = body?.closest('[popover]') ?? null;
    this.#panel?.addEventListener('toggle', this.#toggled);
    this.#panel?.addEventListener('submit', this.#submit);
  }

  disconnectedCallback() {
    if (this.#off) { this.#off(); this.#off = null; }
    if (this.#offActivity) { this.#offActivity(); this.#offActivity = null; }
    if (this.#offMenu) { this.#offMenu(); this.#offMenu = null; }
    if (this.#menu) { document.removeEventListener('visibilitychange', this.#menu.shown); this.#menu.stop(); this.#menu = null; }
    this.#menuRun?.abort();
    this.removeEventListener('submit', this.#submit);
    document.removeEventListener('click', this.#card);
    clearTimeout(this.#timer);
    this.#profileRun?.abort();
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
    this.#changed();
    if (this.#panel?.matches(':popover-open')) this.#fill();
    else if (event.id > this.#seen) this.#toast(event.id);
    this.#seen = Math.max(this.#seen, event.id);
  };

  #listChanged = () => {
    clearTimeout(this.#timer);
    this.#timer = setTimeout(async () => {
      this.#profileRun?.abort();
      const control = new AbortController();
      this.#profileRun = control;
      try { await this.#tray(control); } catch { /* the list stays as it is until the next change */ }
      if (this.#profileRun === control) this.#profileRun = null;
    }, 150);
  };

  // the badges of the menu as they are now, for this person (a page without a menu of places asks for nothing)
  async #badges() {
    if (!this.dataset.menu || !document.querySelector('nav a[data-nav]')) return;
    const control = new AbortController();
    this.#menuRun = control;
    try {
      const markup = await this.#get(this.dataset.menu, null, control);
      if (markup !== null && !control.signal.aborted) syncMenuBadges(fragment(markup), new Set((this.dataset.ownBadges ?? '').split(' ')));
    } catch {
      // the numbers stay as they are until the next change
    } finally {
      if (this.#menuRun === control) this.#menuRun = null;
    }
  }

  // the profile (the sign at the avatar, the line under the name, the number at the bell, what runs in the popover): the server writes it, so when the live channel says that what runs or the notifications changed the part is asked for it
  // once (a burst of events is one ask) and the places are swapped in place. A ring that stays a ring only moves its arc, so its turn is not restarted at every percent.
  #changed = () => {
    if (!this.dataset.profile || !(document.querySelector('[data-profile]') || document.querySelector('[data-np]'))) return;
    clearTimeout(this.#timer);
    this.#timer = setTimeout(() => this.#profile(), 150);
  };

  async #profile() {
    const address = new URL(this.dataset.profile, location.href);
    if (address.origin !== location.origin) return;
    if (document.querySelector('[data-np]')) address.searchParams.set('open', '1');           // the page of the notifications is open: a result that arrives is seen at once
    this.#profileRun?.abort();
    const control = new AbortController();
    this.#profileRun = control;
    try {
      const answer = await fetch(address, { credentials: 'same-origin', headers: { 'X-Base-Part': '1', Accept: 'text/html' }, signal: AbortSignal.any([control.signal, AbortSignal.timeout(LIMIT_MS)]) });
      if (!answer.ok) return;
      await styled(answer);
      const root = fragment(await answer.text()).querySelector('[data-profile-state]');
      if (root && this.#profileRun === control) this.#paint(root);
      await this.#tray(control);
    } catch {
      // the state is as the page was written until the next change
    } finally {
      if (this.#profileRun === control) this.#profileRun = null;
    }
  }

  // the page of the notifications: the tray (what runs, what ended, the notifications) is swapped for the one the server writes now; the page stays where it is
  async #tray(control) {
    const old = document.querySelector('[data-np="tray"]');
    if (!old || !this.dataset.tray) return;
    const address = new URL(old.dataset.src || this.dataset.tray, location.href);
    if (address.origin !== location.origin) return;
    const answer = await fetch(address, { credentials: 'same-origin', headers: { 'X-Base-Part': '1', Accept: 'text/html' }, signal: AbortSignal.any([control.signal, AbortSignal.timeout(LIMIT_MS)]) });
    if (!answer.ok) return;
    await styled(answer);
    const next = fragment(await answer.text()).querySelector('[data-np="tray"]');
    if (next && old.isConnected && !next.isEqualNode(old)) old.replaceWith(next);
  }

  // a click on an unread notice marks it read (the form of "Mark all read" carries the session's token; a link still opens, a card with none only changes)
  #card = (e) => {
    if (e.target instanceof Element && e.target.closest('form')) return;           // a button of the notice answers it itself
    const card = e.target instanceof Element ? e.target.closest('.np-card[data-id]') : null;
    const form = document.getElementById('read-all');
    if (!card || !(form instanceof HTMLFormElement)) return;
    const address = new URL(form.action, location.href);
    if (address.origin !== location.origin) return;
    const body = new URLSearchParams(new FormData(form));
    body.set('do', 'read');
    body.set('id', card.dataset.id);
    card.classList.remove('unread');
    fetch(address, { method: 'POST', body, credentials: 'same-origin', redirect: 'manual', keepalive: true }).then(() => this.#changed(), () => this.#changed());
  };

  #paint(root) {
    const part = (name) => root.querySelector(`[data-for="${name}"]`);
    for (const host of document.querySelectorAll('.act-host[data-sign-host]')) {
      const next = part('sign')?.firstElementChild ?? null;
      const now = host.querySelector(':scope > .act-ring, :scope > .av-sign');
      if (now?.classList.contains('act-ring') && next?.classList.contains('act-ring') && now.getAttribute('class') === next.getAttribute('class')) {
        now.querySelector('.act-arc')?.setAttribute('stroke-dasharray', next.querySelector('.act-arc')?.getAttribute('stroke-dasharray') ?? '25 100');
        continue;
      }
      if (now && next && now.isEqualNode(next)) continue;
      now?.remove();
      if (next) host.append(next.cloneNode(true));
    }
    const line = part('line')?.firstElementChild;
    for (const old of document.querySelectorAll('[data-profile="row"] .pr-line')) if (line) old.replaceWith(line.cloneNode(true));
    const bell = part('bell');
    if (bell) {
      this.#counts(Number.parseInt(bell.dataset.count, 10) + (bell.dataset.count.endsWith('+') ? 1 : 0));
      for (const link of document.querySelectorAll('[data-profile="bell"]')) link.setAttribute('aria-label', bell.dataset.label);
    }
    // what runs, in the popover: swapped only when it changed, so an open popover does not flicker
    const act = part('act')?.querySelector('[data-pop-act]');
    const slot = document.querySelector('.prof-pop [data-pop-act]');
    if (act && slot && !slot.isEqualNode(act)) slot.replaceWith(act.cloneNode(true));
    const label = part('label')?.dataset.label;
    if (label) for (const key of document.querySelectorAll('[data-profile="avatar"], [data-profile="row"] > .pr-open')) key.setAttribute('aria-label', label);
  }

  // every bell of the page shows the same number: the badge that is there changes, one that is missing is made (inside the bell's own box), one at 0 goes
  #counts(unread) {
    const text = unread > 99 ? '99+' : String(unread);
    for (const bell of document.querySelectorAll('a.bell, .d-rel, [data-profile="bell"], [data-profile="avatar"]')) {
      let badge = bell.querySelector('[data-bell="count"]');
      if (unread <= 0) { badge?.remove(); continue; }
      if (!badge) {
        badge = document.createElement('span');
        badge.className = bell.matches('.d-rel') ? 'd-cnt' : bell.matches('[data-profile="bell"], [data-profile="avatar"]') ? 'nav-badge count bell-count' : 'bell-count';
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
    address.searchParams.set('next', location.pathname + location.search);
    const answer = await fetch(address, {
      credentials: 'same-origin',
      headers: { 'X-Base-Part': '1', Accept: 'text/html' },
      signal: AbortSignal.any([control.signal, AbortSignal.timeout(LIMIT_MS)]),
    });
    if (!answer.ok) return null;
    await styled(answer);
    return answer.text();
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
      this.#later(toast, toast.querySelector('form') ? SHOWN_WITH_ANSWERS_MS : toast.querySelector('a') ? SHOWN_WITH_LINK_MS : SHOWN_MS);
    } catch {
      // a toast that fails is only a toast that is missing: the bell has the number and the page has the line
    } finally {
      this.#run.delete(control);
    }
  }

  // the page's notice: in the region, or inside the open centre (which lies over every region of the page)
  #tell(hint, open) {
    const list = open ? this.#panel.querySelector('.notice-panel[data-src]') : null;
    if (list) {
      this.#panel.querySelector(':scope > .toast')?.remove();
      hint.classList.add('still');
      list.before(hint);
    } else this.append(hint);
    this.#later(hint, hint.querySelector('a, form') ? SHOWN_WITH_LINK_MS : SHOWN_MS);
  }

  // a line that goes away by itself is taken away when the stylesheet has faded it (that waits under the pointer and the focus, so the ring and the end agree); one that stands still has its own time
  #later(toast, ms) {
    if (toast.classList.contains('danger')) return;
    if (toast.matches('.hint:not(.still)')) {
      toast.addEventListener('animationend', (e) => { if (e.target === toast && e.animationName === 'hint-away') toast.remove(); });
      return;
    }
    setTimeout(() => {
      if (toast.matches(':hover, :focus-within')) this.#later(toast, AGAIN_MS);
      else toast.remove();
    }, ms);
  }

  // a button of a notice with script: the post goes from here and the person stays as they are (a window of the desk is not loaded again). The answer is a redirect back to this page, whose notice (the hint of the app's page) is taken
  // from it and shown here. Anything else (a form shown again, a question, a refusal) changed nothing: the form is then sent as a browser sends it, so the person sees what the page says.
  async #answer(form, address) {
    const buttons = form.parentElement.querySelectorAll('button');
    for (const b of buttons) b.disabled = true;
    try {
      const answer = await fetch(address, { method: 'POST', body: new URLSearchParams(new FormData(form)), credentials: 'same-origin', headers: { Accept: 'text/html' }, signal: AbortSignal.timeout(LIMIT_MS) });
      if (!answer.ok || !answer.redirected) { form.submit(); return; }
      const hint = fragment(await answer.text()).querySelector('.toast.hint:not(.has-answers)');
      form.closest('.toast')?.remove();
      const open = this.#panel?.matches(':popover-open');
      if (hint) this.#tell(hint, open);
      if (open) await this.#fill();
      this.#changed();
    } catch {
      for (const b of buttons) b.disabled = false;          // no answer: the buttons stay, the person presses again
    }
  }

  #toggled = (e) => {
    if (e.newState === 'open') this.#fill();
    else this.#panelRun?.abort();
  };

  // mark as read, dismiss, read all and clear in the panel (K11): the form is sent here and the list is asked for again, so the page does not reload and the panel stays open (a form without script posts as ever)
  #submit = async (e) => {
    const form = e.target;
    if (!(form instanceof HTMLFormElement) || methodOf(form) !== 'post') return;
    const address = new URL(form.action, location.href);
    if (address.origin !== location.origin) return;
    e.preventDefault();
    if (form.querySelector('input[name="_notice"]')) { await this.#answer(form, address); return; }
    if (form.closest('b-notify')) { HTMLFormElement.prototype.submit.call(form); return; }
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
      const top = body.querySelector('.notice-list')?.scrollTop ?? 0;          // a card taken away: the list stays where the person was
      body.replaceChildren(fragment(markup));
      const list = body.querySelector('.notice-list');
      if (list) list.scrollTop = top;
      this.#counts(body.querySelectorAll('.notice-item.unread').length);
    } catch {
      // a failed ask keeps what is shown: the link under it leads to the page
    } finally {
      if (this.#panelRun === control) { this.#panelRun = null; body.removeAttribute('aria-busy'); const sign = body.querySelector('.notice-loading'); if (sign) sign.hidden = true; }
    }
  }
}

customElements.define('b-notify', BNotify);
