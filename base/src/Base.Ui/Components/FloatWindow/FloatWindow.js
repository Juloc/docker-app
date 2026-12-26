// <b-window>: the window that floats over a page (decision 930). The server wrote it in its state; without script the buttons post to /window and the page loads again. This script changes the state in place and
// posts it in the background, puts the focus into the first field when the person opens it (never on a mere page load), shrinks it on Escape (nothing is discarded) and keeps what was typed: the named form is
// posted 0.8 s after typing stops and when the page is left, and a link or another form of the page waits for that post.
const WAIT = 800;        // after the last key: a reload soon after typing keeps the words
const GIVE_UP = 4000;    // a link is not held longer than this

class BWindow extends HTMLElement {
  #off = [];
  #timer = 0;
  #dirty = false;
  #saving = null;
  #going = false;      // the form that waited is being sent now

  connectedCallback() {
    const on = (target, name, fn, capture) => { target.addEventListener(name, fn, capture); this.#off.push(() => target.removeEventListener(name, fn, capture)); };
    on(this, 'click', (event) => this.#press(event));
    on(this, 'click', (event) => this.#pick(event));
    on(this, 'keydown', (event) => {
      if (event.key !== 'Escape' || event.defaultPrevented || this.dataset.state === 'small' || this.querySelector('details[open]')) return;
      event.preventDefault();
      this.#set('small');
    });
    if (this.dataset.save) {
      on(document, 'input', (event) => this.#typed(event));
      on(document, 'change', (event) => this.#typed(event));
      on(document, 'submit', (event) => this.#submit(event));
      on(document, 'click', (event) => this.#leave(event));
      on(window, 'pagehide', () => this.#save());
      on(document, 'visibilitychange', () => { if (document.visibilityState === 'hidden') this.#save(); });
    }
    if (this.hasAttribute('data-focus')) { this.removeAttribute('data-focus'); this.#into(); }
  }

  disconnectedCallback() {
    for (const off of this.#off) off();
    this.#off = [];
    clearTimeout(this.#timer);
  }

  #into() {
    if (this.dataset.state === 'small') return;
    const body = this.querySelector('.cw-body');
    const first = body.querySelector('[data-first]');
    (first ?? body.querySelector('input:not([type=hidden]):not([disabled]), textarea:not([disabled]), select:not([disabled])'))?.focus({ preventScroll: true });
    // a text marked as the start begins at its very top (a reply above the quoted words)
    if (first instanceof HTMLTextAreaElement) { first.setSelectionRange(0, 0); first.scrollTop = 0; }
  }

  // an action that names a file field of the body opens its choice: the dialog of the field, else the browser's own chooser
  #pick(event) {
    const button = event.target instanceof Element ? event.target.closest('button[data-pick]') : null;
    if (!button) return;
    const field = this.querySelector('.cw-body #' + CSS.escape(button.dataset.pick));
    (field?.querySelector('.pick-open') ?? field?.querySelector('input[type="file"]'))?.click();
  }

  #press(event) {
    const button = event.target instanceof Element ? event.target.closest('button[name="state"]') : null;
    if (!button || !button.getAttribute('form')?.startsWith('cw-state-') || event.button || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
    event.preventDefault();
    const was = this.dataset.state;
    this.#set(button.value);
    if (was === 'small') this.#into();
    else if (button.value !== 'small') this.querySelector(button.value === 'full' ? '.cw-toopen' : '.cw-tofull')?.focus({ preventScroll: true });
  }

  #set(state) {
    this.dataset.state = state;
    if (state === 'small') this.querySelector('.cw-bar').focus({ preventScroll: true });
    const form = this.querySelector('form.cw-state');
    const body = new URLSearchParams(new FormData(form));
    body.set('state', state);
    body.set('quiet', '1');
    fetch(form.getAttribute('action'), { method: 'POST', body, credentials: 'same-origin', redirect: 'manual', keepalive: true }).catch(() => {});
  }

  #form() { return document.getElementById(this.dataset.form); }

  #typed(event) {
    if (!event.target.form || event.target.form !== this.#form()) return;
    this.#dirty = true;
    this.#say('');
    clearTimeout(this.#timer);
    this.#timer = setTimeout(() => this.#save(), WAIT);
  }

  #say(text) { this.querySelector('.cw-saved').textContent = text; }

  // one post at a time, so an older one can never land after a newer one
  #save() {
    clearTimeout(this.#timer);
    if (this.#saving) return this.#saving.then(() => this.#save());
    const form = this.#form();
    if (!this.#dirty || !form) return Promise.resolve();
    this.#dirty = false;
    const body = new URLSearchParams();
    for (const [name, value] of new FormData(form)) if (typeof value === 'string') body.append(name, value);
    // a browser keeps at most 64 KiB of requests alive past the page
    this.#saving = fetch(this.dataset.save, { method: 'POST', body, credentials: 'same-origin', redirect: 'manual', keepalive: body.toString().length < 60000, headers: { 'X-Base-Save': '1' } })
      .then((answer) => answer.status === 204, () => false)
      .then((ok) => { this.#saving = null; if (!ok) this.#dirty = true; this.#say(ok ? this.dataset.saved : this.dataset.unsaved); });
    return this.#saving;
  }

  #pending() { return this.#dirty || !!this.#saving; }

  #wait() { return Promise.race([this.#save(), new Promise((done) => setTimeout(done, GIVE_UP))]); }

  // the next page is written by the server with what it holds, so it must hold what was typed first
  #leave(event) {
    if (!this.#pending() || event.defaultPrevented || event.button || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
    const link = event.target instanceof Element ? event.target.closest('a[href]') : null;
    if (!link || link.target || link.hasAttribute('download') || link.hasAttribute('data-dialog') || link.origin !== location.origin || link.getAttribute('href').startsWith('#')) return;
    event.preventDefault();
    this.#wait().then(() => location.assign(link.href));
  }

  #submit(event) {
    const form = event.target;
    if (event.defaultPrevented || this.#going) return;
    // the window's own form is sent with what it holds: no late save of the same words after it
    if (form === this.#form()) {
      clearTimeout(this.#timer);
      this.#dirty = false;
      if (!this.#saving) return;
    } else if (!this.#pending()) return;
    event.preventDefault();
    const by = event.submitter;
    this.#wait().then(() => { this.#going = true; form.requestSubmit(by); this.#going = false; });
  }
}

customElements.define('b-window', BWindow);
