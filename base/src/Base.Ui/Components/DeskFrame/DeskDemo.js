// <b-deskdemo>: a pretend remote host for the catalogue's demo desk, only for a look at the taskbar with a remote app. While a window of the app "remote" is open it tells the desk two remote sessions with windows
// (desk.setSession, with the programs each machine has pinned and can start) and answers the asks the desk sends (the "desk-remote" event: activate, minimise, close, launch, pin, order, end) the way a real host would: it changes its own list and tells the desk again. When the Remote window closes it
// forgets the sessions (setSession with no windows). The window's own parts (.rm-win with data-session and data-rid) are drawn by the server; this only shows, hides and fronts them. Nothing here is used by an app.
// <b-deskupdates>: the Updates mock window. It only PLAYS the steps of an update (SEC-05: createElement and textContent only, no markup). A real host gets the progress by polling its OWN server's status endpoint
// (the page asks its own server, the server asks the update agent); the browser never talks to the update agent.
class BDeskDemo extends HTMLElement {
  #desk = null;
  #sessions = {};
  #told = false;
  #cur = 'office';
  #front = null;
  #watch = null;
  #serial = 0;                // the id of the next window a program is started in

  connectedCallback() {
    this.#desk = this.closest('b-desk');
    try { this.#sessions = JSON.parse(this.dataset.sessions ?? '{}'); } catch { this.#sessions = {}; }      // the words are the server's (I18N-01)
    if (!this.#desk) return;
    this.#desk.addEventListener('desk-remote', this.#ask);
    this.#desk.addEventListener('click', this.#click);
    queueMicrotask(() => {
      const work = this.#desk?.querySelector('.d-work');
      if (!work) return;
      this.#watch = new MutationObserver(this.#sync);
      this.#watch.observe(work, { childList: true });
      this.#sync();
    });
  }

  disconnectedCallback() {
    this.#desk?.removeEventListener('desk-remote', this.#ask);
    this.#desk?.removeEventListener('click', this.#click);
    this.#watch?.disconnect();
  }

  get #win() { return this.#desk?.querySelector('.d-work > .d-win[data-app="remote"]'); }

  // the host tells the sessions only while its app is open, and forgets them when it closes
  #sync = () => {
    const open = !!this.#win;
    if (open && !this.#told) { this.#told = true; this.#tell(); this.#show(); }
    else if (!open && this.#told) {
      this.#told = false;
      for (const [id, s] of Object.entries(this.#sessions)) this.#desk.setSession?.(id, s.name, []);
    }
  };

  #tell() { for (const [id, s] of Object.entries(this.#sessions)) this.#desk.setSession?.(id, s.name, s.windows, { pins: s.pins, programs: s.programs }); }

  // the pill, the count and which .rm-win shows: those of the current session that are not minimised
  #show() {
    const win = this.#win;
    const s = this.#sessions[this.#cur];
    if (!win || !s) return;
    const name = win.querySelector('.rm-name');
    if (name) name.textContent = s.name;
    const n = win.querySelector('.rm-n');
    if (n) n.textContent = String(s.windows.length);
    for (const el of win.querySelectorAll('.rm-win')) {
      const w = this.#sessions[el.dataset.session]?.windows.find((x) => x.id === el.dataset.rid);
      if (!w) { el.remove(); continue; }
      el.hidden = !!w.min || el.dataset.session !== this.#cur;
      el.classList.toggle('front', !!this.#front && this.#front.session === el.dataset.session && this.#front.id === el.dataset.rid);
    }
  }

  // what the desk asks, and what a press inside the window asks, are the same: the host answers
  #act(action, session, id, more = {}) {
    const s = this.#sessions[session];
    if (!s) return;      // a stale ask (the session is gone): the host answers nothing
    if (action === 'end') {
      delete this.#sessions[session];
      if (this.#front?.session === session) this.#front = null;
      if (this.#cur === session) this.#cur = Object.keys(this.#sessions)[0] ?? this.#cur;
      this.#desk.setSession?.(session, s.name, []);
      this.#tell();
      this.#show();
      return;
    }
    if (action === 'pin') {      // the machine keeps its own pins
      if (typeof more.app !== 'string') return;
      s.pins = more.on ? [...s.pins.filter((a) => a !== more.app), more.app] : s.pins.filter((a) => a !== more.app);
      this.#tell();
      return;
    }
    if (action === 'order') {      // the machine keeps the order of its pins
      if (!Array.isArray(more.apps)) return;
      s.pins = more.apps.filter((a) => s.pins.includes(a));
      this.#tell();
      return;
    }
    if (action === 'launch') {      // a new window of a program the machine has; it comes to the front
      const p = s.programs.find((x) => x.app === more.app);
      if (!p) return;
      const made = { id: 'n' + (++this.#serial), app: p.app, title: '' };
      s.windows.push(made);
      this.#cur = session;
      this.#tell();
      this.#front = { session, id: made.id };
      this.#show();
      const win = this.#win;
      if (win) this.#desk.raise?.(win);
      this.#desk.activateRemote?.(session, made.id);
      return;
    }
    const w = s.windows.find((x) => x.id === id);
    if (!w) return;      // a stale ask: the host answers nothing
    if (action === 'close') { s.windows = s.windows.filter((x) => x !== w); if (this.#front?.session === session && this.#front.id === id) this.#front = null; }
    else if (action === 'minimise') { w.min = true; if (this.#front?.session === session && this.#front.id === id) this.#front = null; }
    else if (action === 'activate') {
      w.min = false;
      this.#cur = session;
      this.#front = { session, id };
      this.#tell();
      this.#show();
      const win = this.#win;
      if (win) this.#desk.raise?.(win);      // the Remote window comes to the front of the desk, then the remote window in it
      this.#desk.activateRemote?.(session, id);
      return;
    }
    this.#tell();
    this.#show();
  }

  #ask = (e) => { const { action, session, id, ...more } = e.detail; this.#act(action, session, id, more); };

  #click = (e) => {
    const win = this.#win;
    if (!win || !win.contains(e.target)) return;
    if (e.target.closest('.rm-pill')) {      // the pill switches between the two sessions
      const ids = Object.keys(this.#sessions);
      this.#cur = ids[(ids.indexOf(this.#cur) + 1) % ids.length] ?? this.#cur;
      this.#show();
      return;
    }
    const rm = e.target.closest('.rm-win');
    if (!rm) return;
    const { session, rid } = rm.dataset;
    const ctl = e.target.closest('[data-rm]')?.dataset.rm;
    this.#act(ctl === 'min' ? 'minimise' : ctl === 'close' ? 'close' : 'activate', session, rid);
  };
}

class BDeskUpdates extends HTMLElement {
  #steps = [];
  #timers = new Set();

  connectedCallback() {
    this.#steps = (this.dataset.steps ?? '').split('|');
    this.addEventListener('click', this.#click);
  }

  disconnectedCallback() {
    this.removeEventListener('click', this.#click);
    for (const t of this.#timers) clearInterval(t);
    this.#timers.clear();
    for (const row of this.querySelectorAll('.up-row.busy')) this.#idle(row);
  }

  #click = (e) => {
    const b = e.target.closest('button');
    if (!b || b.disabled) return;
    if (b.classList.contains('up-all')) this.#all();
    else if (b.classList.contains('up-go')) this.#run(b.closest('.up-row'));
  };

  #idle(row) {
    row.classList.remove('busy');
    row.querySelector('.up-prog').hidden = true;
    row.querySelector('.up-go').disabled = false;
    this.#sheet(row, null);
    this.#lock();
  }

  // the desk's own key and sheet (DeskUpdates.js) show what runs: the ring for every update, the sheet over the screen for JulOS itself; a real host's server says this, here the demo does
  #sheet(row, self) {
    const left = this.querySelectorAll('.up-row:not(.done)').length;
    document.querySelector('b-updates')?.show?.({ count: left, running: self ? self.fraction : null, self: row.dataset.id === 'julos' ? self : null });
  }

  // the buttons for all wait while one runs or when nothing is left
  #lock() {
    const all = this.querySelector('.up-all');
    if (all) all.disabled = !!this.querySelector('.up-row.busy') || !this.querySelector('.up-row:not(.done)');
  }

  async #all() {
    for (const row of this.querySelectorAll('.up-row:not(.done)')) { if (!this.isConnected) return; await this.#run(row); }
  }

  // plays the five steps in about four seconds: the bar, the step's name; for JulOS itself the overlay over the whole window shows the same
  #run(row) {
    return new Promise((resolve) => {
      if (!row || row.classList.contains('done') || row.classList.contains('busy')) { resolve(); return; }
      row.classList.add('busy');
      row.querySelector('.up-go').disabled = true;
      const prog = row.querySelector('.up-prog');
      prog.hidden = false;
      const bar = prog.querySelector('.up-bar'), label = prog.querySelector('.up-step');
      this.#lock();
      let p = 0;
      const timer = setInterval(() => {
        p += 2;
        const at = Math.min(this.#steps.length - 1, Math.floor(p / (100 / this.#steps.length)));
        bar.value = p;
        label.textContent = this.#steps[at] ?? '';
        this.#sheet(row, { from: '1.0.1', to: '1.0.2', step: at, fraction: p, done: p >= 100 });
        if (p < 100) return;
        clearInterval(timer);
        this.#timers.delete(timer);
        this.#idle(row);
        row.classList.add('done');
        this.#sheet(row, null);
        row.querySelector('.up-ver').textContent = '1.0.2';
        row.querySelector('.up-ok').hidden = false;
        row.querySelector('.up-go').hidden = true;
        this.#lock();
        resolve();
      }, 80);
      this.#timers.add(timer);
    });
  }
}

customElements.define('b-deskdemo', BDeskDemo);
customElements.define('b-deskupdates', BDeskUpdates);
