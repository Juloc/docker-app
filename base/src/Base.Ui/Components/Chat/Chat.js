// <b-chat>: the chat of ChatView (CODE-06). The server wrote a thread and a form that works without this script; with it the question goes to data-turn and the answer is written as it comes. The stream carries the server's
// own markup ({keep, html}: keep the first elements of the answer, put html after them), so what streams and what is stored is written by one renderer (ChatRun.cs). A lost connection is taken up again from data-resume with
// the number of the last event; the page follows the text only while the reader is at the bottom. Words come from data- attributes.
import { announce, fragment, h, icon, linked, word } from './dom.js';

const NEAR = 4, STALL_MS = 40000, THINK_MS = 8000, SECONDS_MS = 30000, QUIET_MS = 1500, STOP_WAIT_MS = 3000;
// whatever lies at the bottom of a window over the page: the phone's pill, the pill of a computer with the page's actions, the app's own bar
const BARS = '.pill, .actions-dock:not(.sel-only), .frame-bar:not([hidden])';

const newId = () => [...crypto.getRandomValues(new Uint8Array(16))].map((b) => b.toString(16).padStart(2, '0')).join('');

class BChat extends HTMLElement {
  #off = null;
  #thread; #form; #box; #send; #latest; #line; #dock; #main;
  #run = null;
  #follow = true;
  #touching = false;
  #lastY = 0;
  #timer = 0;
  #watch = null;
  #bars = null;
  #wake = null;

  connectedCallback() {
    this.#thread = this.querySelector('.chat-thread');
    this.#form = this.querySelector('form.chat-composer');
    this.#box = this.#form?.querySelector('.chat-input');
    this.#send = this.#form?.querySelector('.chat-send');
    this.#latest = this.querySelector('.chat-latest');
    this.#line = this.querySelector('.chat-line');
    this.#dock = this.querySelector('.chat-dock');
    this.#main = this.querySelector('.chat-main');
    if (!this.#thread || !this.#form || !this.#box || !this.#send) return;
    this.#off = new AbortController();
    const signal = this.#off.signal;
    const on = (target, type, fn, options) => target.addEventListener(type, fn, { ...options, signal });

    on(this.#form, 'submit', (e) => this.#submit(e));
    on(this, 'click', (e) => this.#click(e));
    on(this.#box, 'keydown', (e) => this.#key(e));
    on(this.#box, 'input', () => this.#grow());
    // a tap on the key keeps the keyboard of a phone where it is
    on(this.#send, 'pointerdown', (e) => { if (document.activeElement === this.#box) e.preventDefault(); });
    on(this, 'change', (e) => this.#chosen(e));
    on(this, 'input', (e) => this.#find(e));
    on(this, 'keydown', (e) => { if (e.key === 'Enter' && e.target.classList?.contains('chat-find')) e.preventDefault(); });

    this.#lastY = scrollY;
    on(window, 'scroll', () => this.#scrolled(), { passive: true });
    on(window, 'wheel', (e) => { if (e.deltaY < 0) this.#leave(); }, { passive: true });
    let finger = 0;
    on(window, 'touchstart', (e) => { this.#touching = true; finger = e.touches[0].clientY; }, { passive: true });
    on(window, 'touchmove', (e) => { if (e.touches[0].clientY > finger + 2) this.#leave(); finger = e.touches[0].clientY; }, { passive: true });
    for (const end of ['touchend', 'touchcancel']) on(window, end, (e) => { this.#touching = e.touches.length > 0; }, { passive: true });
    on(window, 'resize', () => this.#fit());
    if (window.visualViewport) { on(visualViewport, 'resize', () => this.#fit()); on(visualViewport, 'scroll', () => this.#fit()); }
    on(this.#box, 'focus', () => requestAnimationFrame(() => this.#fit()));
    on(this.#box, 'blur', () => requestAnimationFrame(() => this.#fit()));
    on(window, 'offline', () => { if (this.#run) { this.#say(word(this, 'wLost')); this.#run.ctrl?.abort(); } });
    on(window, 'online', () => this.#wake?.());
    on(document, 'visibilitychange', () => { if (document.visibilityState === 'visible') this.#wake?.(); });

    this.#watch = new ResizeObserver(() => { this.#bottom(); this.#paintLatest(); this.#fades(); });
    this.#watch.observe(this.#thread);
    this.#watch.observe(this.#dock);
    // a bar that shows itself later (the app's own, a pill) or grows: the field was measured without it and would stay behind it
    this.#bars = new ResizeObserver(() => this.#fit());
    for (const each of document.querySelectorAll('.pill, .actions-dock, .frame-bar')) this.#bars.observe(each);
    this.#fit();
    this.#grow();
    if (!location.hash) {
      this.#bottom();
      on(window, 'load', () => this.#bottom());
      document.fonts?.ready.then(() => this.#bottom());
    }
    this.#takeUp();
  }

  disconnectedCallback() {
    this.#off?.abort();
    this.#watch?.disconnect();
    this.#bars?.disconnect();
    clearInterval(this.#timer);
    if (this.#run) { this.#run.halted = true; this.#run.ctrl?.abort(); this.#run = null; this.#wake?.(); }
  }

  // ---- the page and the keyboard ----

  // the field stays above the keyboard and above whatever bar of the app lies at the bottom; a short chat fills the window, so the field is at its bottom
  #fit() {
    const view = window.visualViewport;
    const keyboard = view && view.scale < 1.05 ? Math.max(0, Math.round(innerHeight - view.height - view.offsetTop)) : 0;
    let bar = 0;
    for (const each of document.querySelectorAll(BARS)) {
      const r = each.getBoundingClientRect();
      if (r.height > 0 && r.top > innerHeight / 2 && getComputedStyle(each).visibility !== 'hidden') bar = Math.max(bar, innerHeight - r.top);
    }
    const bottom = Math.max(keyboard, Math.round(bar)) + 8;
    this.style.setProperty('--chat-bottom', bottom + 'px');
    const top = this.#main.getBoundingClientRect().top + scrollY;
    this.style.setProperty('--chat-min', Math.max(0, Math.floor(innerHeight - top - bottom)) + 'px');
    this.#bottom();
  }

  #grow() {
    if (CSS.supports('field-sizing', 'content')) return;
    this.#box.style.height = 'auto';
    this.#box.style.height = this.#box.scrollHeight + 'px';          // the stylesheet holds it at five lines
  }

  // ---- following ----

  get #distance() { return document.documentElement.scrollHeight - scrollY - innerHeight; }

  #scrolled() {
    const y = scrollY;
    if (this.#distance <= NEAR) this.#follow = true;
    else if (y < this.#lastY - 1) this.#follow = false;
    this.#lastY = y;
    this.#paintLatest();
  }

  #leave() { if (this.#distance > 0 || document.documentElement.scrollHeight > innerHeight) { this.#follow = false; this.#paintLatest(); } }

  #bottom() {
    if (!this.#follow || this.#touching) return;
    scrollTo({ top: document.documentElement.scrollHeight, behavior: 'instant' });
    this.#lastY = scrollY;
  }

  #paintLatest() {
    if (!this.#latest) return;
    const away = !this.#follow && this.#distance > 40;
    this.#latest.hidden = !away;
    if (!away) this.#latest.classList.remove('fresh');
  }

  // what is wider than its place fades at the right edge while more follows
  #fades() {
    for (const t of this.#thread.querySelectorAll('.md-table, .md-code > pre')) {
      const paint = () => t.classList.toggle('more', t.scrollWidth - t.clientWidth - t.scrollLeft > 2);
      paint();
      if (!t.dataset.fades) { t.dataset.fades = '1'; t.addEventListener('scroll', paint, { passive: true }); }
    }
  }

  // ---- the composer and the keys ----

  #key(e) {
    if (e.key !== 'Enter' || e.shiftKey || e.isComposing) return;
    // a phone's Enter is a new line; a keyboard sends (Ctrl or Cmd and Enter send everywhere)
    if (!(e.ctrlKey || e.metaKey || matchMedia('(pointer: fine)').matches)) return;
    e.preventDefault();
    if (!this.#run && !this.#send.disabled && this.#box.value.trim()) this.#form.requestSubmit(this.#send);
  }

  #submit(e) {
    if (!this.dataset.turn || !window.fetch || !window.TextDecoder) return;          // the form posts the page
    e.preventDefault();
    const retry = e.submitter?.name === 'retry' ? e.submitter : null;
    if (retry) { if (!this.#run) this.#again(retry); return; }
    if (this.#run) { if (e.submitter === this.#send) this.#stop(); return; }
    const text = this.#box.value.trim();
    if (!text) return;
    const id = newId();
    this.#box.value = '';
    this.#grow();
    this.#thread.querySelector('.chat-empty')?.remove();
    const mine = h('div', { class: 'chat-msg me', 'data-q': id }, h('span', { class: 'sr-only', text: word(this, 'wMe') }), h('div', { class: 'chat-bubble', text }));
    this.#thread.append(mine);
    const answer = this.#answer(id);
    this.#thread.append(answer);
    this.#start({ q: id, el: answer, mine, text }, this.#turn(text, id, false));
  }

  #again(button) {
    const id = button.value;
    const failed = button.closest('.chat-failed')?.closest('.chat-msg');
    const text = this.#thread.querySelector(`.chat-msg.me[data-q="${CSS.escape(id)}"] .chat-bubble`)?.textContent ?? '';
    const answer = this.#answer(id);
    if (failed) failed.replaceWith(answer); else this.#thread.append(answer);
    this.#start({ q: id, el: answer, mine: null, text: '' }, this.#turn(text, id, true));
  }

  // the body of a turn: the words, the question's id, the page's language and every choice of the composer
  #turn(text, id, again) {
    const body = {};
    for (const [name, value] of new FormData(this.#form)) if (!name.startsWith('_') && typeof value === 'string') body[name] = value;
    Object.assign(body, { text, id, lang: this.dataset.lang });
    delete body.retry;
    if (again) body.again = true;
    return { url: this.dataset.turn, init: { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Base': '1', Accept: 'text/event-stream' }, body: JSON.stringify(body) } };
  }

  #answer(id) {
    return h('div', { class: 'chat-msg ai running', 'data-q': id }, h('span', { class: 'sr-only', text: word(this, 'wAnswer') }), h('div', { class: 'chat-body' }));
  }

  // a page loaded in the middle of an answer goes on from where it is
  #takeUp() {
    const el = this.#thread.querySelector('.chat-msg.running[data-seq]');
    if (!el || !this.dataset.resume) return;
    const run = { q: el.dataset.q, el, mine: null, text: '', n: Number(el.dataset.seq) || 0, started: true };
    this.#start(run, this.#resume(run));
  }

  #resume(run) {
    const url = new URL(this.dataset.resume, location.href);
    url.searchParams.set('after', String(run.n));
    url.searchParams.set('question', run.q);
    return { url: url.pathname + url.search, init: { headers: { Accept: 'text/event-stream' } } };
  }

  // ---- one answer ----

  async #start(run, request) {
    Object.assign(run, { body: run.el.querySelector('.chat-body'), n: run.n ?? 0, attempts: 0, changed: Date.now(), heard: Date.now(), done: false, halted: false });
    run.wait = h('div', { class: 'chat-wait' }, h('span', { class: 'chat-dots', 'aria-hidden': 'true' }, h('i'), h('i'), h('i')), h('span', { class: 'chat-wait-words' }));
    run.el.append(run.wait);
    this.#run = run;
    this.#busy(true);
    this.#say('');
    this.#follow = true;
    this.#bottom();
    if (run.text) announce(word(this, 'wComing'));
    this.#timer = setInterval(() => this.#tick(), 500);
    this.#tick();
    while (this.#run === run && !run.done && !run.halted) {
      run.ctrl = new AbortController();
      run.heard = Date.now();
      try {
        const res = await fetch(request.url, { ...request.init, credentials: 'same-origin', signal: run.ctrl.signal });
        if (!res.ok || !res.body) { await this.#refused(run, res); return; }
        run.started = true;
        this.#say('');
        await this.#read(run, res);
      } catch { /* the connection broke, or we broke it: taken up below */ }
      if (run.done || run.halted || this.#run !== run) break;
      if (!this.dataset.resume) { this.#gone(run); return; }
      this.#say(word(this, 'wLost'));
      await new Promise((resolve) => {
        const wait = setTimeout(resolve, Math.min(8000, 500 * 2 ** run.attempts++));
        this.#wake = () => { clearTimeout(wait); resolve(); };
      });
      this.#wake = null;
      request = this.#resume(run);
    }
  }

  async #read(run, res) {
    const reader = res.body.getReader();
    const decoder = new TextDecoder();
    let buffer = '';
    for (;;) {
      const { value, done } = await reader.read();
      if (done) return;
      run.heard = Date.now();
      buffer += decoder.decode(value, { stream: true });
      let at;
      while ((at = buffer.indexOf('\n\n')) >= 0) {
        const frame = buffer.slice(0, at);
        buffer = buffer.slice(at + 2);
        let name = 'message';
        const lines = [];
        for (const line of frame.split('\n')) {
          if (line.startsWith('event:')) name = line.slice(6).trim();
          else if (line.startsWith('data:')) lines.push(line.slice(5).replace(/^ /, ''));
        }
        if (!lines.length) continue;
        const data = JSON.parse(lines.join('\n'));
        if (run.halted || this.#run !== run) { reader.cancel(); return; }
        if (name === 'start') { if (run.stopping) this.#askStop(run); continue; }
        // an end of the transport (too long, the session): no part of the answer, taken up again
        if (data.keep === undefined) { reader.cancel(); return; }
        if (data.keep > run.body.children.length) { run.n = 0; reader.cancel(); return; }
        run.attempts = 0;
        if (data.css?.length) await linked(data.css.filter(own));
        for (const src of (data.js ?? []).filter(own)) if (!document.head.querySelector(`script[src="${src}"]`)) document.head.append(h('script', { type: 'module', src }));
        this.#apply(run, data);
        if (data.state !== 'running') { reader.cancel(); this.#finish(run, data.state); return; }
      }
    }
  }

  // keep the first elements, put the server's ones after them; an element that did not change stays the node it is
  #apply(run, data) {
    run.n = data.n;
    const next = [...fragment(data.html).children];
    const old = [...run.body.children];
    let changed = old.length !== data.keep + next.length;
    next.forEach((node, i) => {
      const was = old[data.keep + i];
      if (!was) { run.body.append(node); return; }
      if (was.isEqualNode(node)) return;
      changed = true;
      const scrolled = was.querySelector('pre')?.scrollLeft || was.scrollLeft;
      const open = [...was.querySelectorAll('details')].map((d) => d.open);
      was.replaceWith(node);
      node.querySelectorAll('details').forEach((d, k) => { d.open = !!open[k]; });
      if (scrolled) (node.querySelector('pre') ?? node).scrollLeft = scrolled;
    });
    for (const gone of old.slice(data.keep + next.length)) gone.remove();
    if (!changed) return;
    run.changed = Date.now();
    if (!this.#follow) this.#latest?.classList.add('fresh');
    this.#tick();
    this.#fades();
    this.#bottom();
  }

  #tick() {
    const run = this.#run;
    if (!run?.wait) return;
    const now = Date.now();
    const quiet = now - run.changed;
    run.wait.classList.toggle('quiet', run.body.children.length > 0 && quiet < QUIET_MS);
    const words = quiet >= SECONDS_MS ? word(this, 'wSeconds').replace('{n}', String(Math.floor(quiet / 1000))) : quiet >= THINK_MS ? word(this, 'wThinking') : '';
    const said = run.wait.querySelector('.chat-wait-words');
    if (said.textContent !== words) said.textContent = words;
    if (now - run.heard > STALL_MS) run.ctrl?.abort();
  }

  #finish(run, state) {
    run.done = true;
    clearTimeout(run.stopTimer);
    run.el.classList.remove('running');
    delete run.el.dataset.seq;
    run.wait.remove();
    this.#run = null;
    clearInterval(this.#timer);
    this.#busy(false);
    this.#say('');
    this.#bottom();
    this.#paintLatest();
    const said = run.body.cloneNode(true);
    for (const each of said.querySelectorAll('button, .chat-under')) each.remove();
    announce((state === 'stopped' ? word(this, 'wStopped') + '. ' : '') + said.textContent.trim());
  }

  // the server said no: before the question was taken, the words go back into the field
  async #refused(run, res) {
    if (run.started) { this.#gone(run); return; }
    let why = word(this, 'wNotsent');
    try { why = (await res.json()).message || why; } catch { /* not a JSON answer */ }
    if (res.status === 404 && run.attempts > 0) why = word(this, 'wNotsent');
    this.#finish(run, 'refused');
    if (run.mine) {
      run.mine.remove();
      run.el.remove();
      this.#box.value = this.#box.value ? run.text + '\n' + this.#box.value : run.text;
      this.#grow();
    } else run.el.remove();
    this.#say(why);
    announce(why);
  }

  // the rest cannot be fetched: what is there stays, and the page can be loaded again
  #gone(run) {
    const said = h('div', { class: 'chat-failed' }, h('span', { class: 'chat-failed-words', text: word(this, 'wGone') }), h('button', { type: 'button', class: 'btn sm outline chat-reload', text: word(this, 'wReload') }));
    this.#finish(run, 'gone');
    run.el.append(said);
    announce(word(this, 'wGone'));
    this.#bottom();
  }

  #stop() {
    const run = this.#run;
    if (!run || run.stopping) return;
    run.stopping = true;
    this.#send.disabled = true;
    if (this.dataset.stop) this.#askStop(run);
    // the stopped answer comes over the stream; where it does not, what is on screen is kept and says so
    run.stopTimer = setTimeout(() => {
      if (this.#run !== run) return;
      run.halted = true;
      run.ctrl?.abort();
      this.#finish(run, 'stopped');
      if (!run.body.querySelector('.chat-stopped')) run.body.append(h('p', { class: 'chat-stopped', text: word(this, 'wStopped') }));
    }, this.dataset.stop ? STOP_WAIT_MS : 0);
  }

  #askStop(run) {
    fetch(this.dataset.stop, { method: 'POST', credentials: 'same-origin', headers: { 'Content-Type': 'application/json', 'X-Base': '1' }, body: JSON.stringify({ question: run.q }) }).catch(() => { /* the timer keeps what is there */ });
  }

  // one key: send while nothing runs, stop while an answer runs; the field is never shut, the next question can be written
  #busy(on) {
    this.#form.classList.toggle('running', on);
    const name = word(this, on ? 'wStop' : 'wSend');
    this.#send.setAttribute('aria-label', name);
    this.#send.title = name;
    if (!on) this.#send.disabled = false;
  }

  #say(words) {
    if (!this.#line) return;
    this.#line.textContent = words;
    this.#line.hidden = !words;
  }

  #click(e) {
    const t = e.target.closest?.('button');
    if (!t) return;
    if (t.classList.contains('chat-latest')) {
      this.#touching = false;
      this.#follow = true;
      t.classList.remove('fresh');
      this.#bottom();
      t.hidden = true;
    } else if (t.classList.contains('chat-reload')) location.reload();
    else if (t.classList.contains('md-copy')) this.#copy(t, t.closest('.md-code').querySelector('code').textContent);
    else if (t.classList.contains('chat-copy')) this.#copy(t, t.closest('.chat-under').querySelector('.chat-src').textContent);
  }

  async #copy(button, text) {
    let done = true;
    try { await navigator.clipboard.writeText(text); } catch {
      // a page without a secure context has no clipboard: the old way, through a field that is gone again
      const area = h('textarea', { class: 'sr-only', 'aria-hidden': 'true' });
      area.value = text;
      document.body.append(area);
      area.select();
      done = document.execCommand('copy');
      area.remove();
    }
    announce(word(this, done ? 'wCopied' : 'wNocopy'));
    if (!done) return;
    button.replaceChildren(icon(this, 'check'));
    setTimeout(() => button.replaceChildren(icon(this, 'copy')), 1600);
  }

  // the key names the chosen option of the first group
  #chosen(e) {
    const group = e.target.closest?.('.chat-group');
    if (!group || e.target.type !== 'radio' || group !== group.parentElement.firstElementChild) return;
    const named = this.querySelector('.chat-named');
    if (named) named.textContent = e.target.parentElement.querySelector('.chat-option-words').textContent;
  }

  #find(e) {
    if (!e.target.classList?.contains('chat-find')) return;
    const look = e.target.value.trim().toLowerCase();
    for (const option of e.target.parentElement.querySelectorAll('.chat-option')) option.hidden = !option.textContent.toLowerCase().includes(look);
  }
}

// only files of this server, as the server names them
const own = (address) => /^\/a\/[0-9a-f]{16}\/[A-Za-z0-9._/-]+\.(css|js)$/.test(address);

customElements.define('b-chat', BChat);
