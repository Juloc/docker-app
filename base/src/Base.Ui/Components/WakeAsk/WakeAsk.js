// <b-wake>: the progress of a wake, with script (decision 734). While the dialog is open it asks the app's status address (GET, JSON {state, step, readyInSeconds, error?}) every 3 seconds, moves the steps, the seconds and the meter,
// goes to the address the server wrote when the state is "ready", and shows the error the server wrote for the code when it is "error". It writes only text (textContent) and class names, never markup (SEC-05), and asks nothing but
// a path of this server. One timer: it stops when the element leaves the page, when the dialog is closed, and when the wake ended. Without script the page's own refresh does the same, slower (WakeAsk.cs).
const TICK_MS = 1000;
const POLL_EVERY = 3;       // ticks: 3 seconds

const local = (p) => {
  if (typeof p !== 'string' || !p.startsWith('/') || p.startsWith('//') || p.includes('\\')) return null;
  const u = new URL(p, location.origin);
  return u.origin === location.origin ? u.pathname + u.search : null;
};

class BWake extends HTMLElement {
  #timer = null;
  #busy = false;
  #ticks = 0;
  #t0 = 0;
  #estimate = 1;
  #status = null;
  #then = null;

  connectedCallback() {
    this.#status = local(this.dataset.status);
    this.#then = local(this.dataset.then);
    if (!this.#status || !this.#then) return;
    const elapsed = Number(this.dataset.elapsed) || 0;
    this.#estimate = Math.max(1, Number(this.dataset.estimate) || 1);
    this.#t0 = Date.now() - elapsed * 1000;
    this.#timer = setInterval(() => this.#tick(), TICK_MS);
  }

  disconnectedCallback() { this.#stop(); }

  #stop() {
    if (this.#timer) { clearInterval(this.#timer); this.#timer = null; }
  }

  #open() {
    if (!this.isConnected) return false;
    const d = this.closest('dialog');
    return !d || (d.hasAttribute('open') && d.isConnected);
  }

  #tick() {
    if (!this.#open()) { this.#stop(); return; }
    this.#show();
    this.#ticks++;
    if ((this.#ticks - 1) % POLL_EVERY === 0 && !this.#busy && !document.hidden) this.#poll();
  }

  async #poll() {
    this.#busy = true;
    try {
      const r = await fetch(this.#status, { method: 'GET', credentials: 'same-origin', headers: { Accept: 'application/json' } });
      if (!r.ok) return;                      // a late or lost answer costs a few seconds, nothing else
      const j = await r.json();
      if (!this.#open()) return;
      this.#apply(j);
    } catch { /* asked again in 3 seconds */ } finally { this.#busy = false; }
  }

  #apply(j) {
    if (!j || typeof j !== 'object') return;
    if (j.state === 'ready') { this.#stop(); location.assign(this.#then); return; }
    if (j.state === 'error') { this.#stop(); this.#fail(typeof j.error === 'string' ? j.error : ''); return; }
    if (typeof j.step === 'string') this.#steps(j.step);
    const left = Number(j.readyInSeconds);
    if (Number.isFinite(left) && left >= 0) this.#estimate = Math.max(1, Math.round(this.#elapsed() + left));
    this.#show();
  }

  #elapsed() { return Math.max(0, Math.floor((Date.now() - this.#t0) / 1000)); }

  // the steps before the named one are done, it is the one running, the rest wait; an unknown step changes nothing
  #steps(id) {
    const items = [...this.querySelectorAll('li.ap-step')];
    const at = items.findIndex((li) => li.dataset.step === id);
    if (at < 0) return;
    items.forEach((li, i) => {
      const cls = i < at ? 'ok' : i === at ? 'run' : 'wait';
      if (li.classList.contains(cls)) return;
      li.classList.remove('ok', 'run', 'wait');
      li.classList.add(cls);
      if (cls === 'run') li.setAttribute('aria-current', 'step'); else li.removeAttribute('aria-current');
      const mark = li.querySelector('.ap-mark');
      mark.replaceChildren();
      if (cls === 'run') mark.append(document.createElement('i'));
      else if (cls === 'ok') { const t = this.querySelector('template[data-check]'); if (t) mark.append(t.content.cloneNode(true)); }
      const state = li.querySelector('.ap-state');
      if (state) state.textContent = cls === 'ok' ? this.dataset.tOk : cls === 'run' ? this.dataset.tRun : this.dataset.tWait;
    });
  }

  // the seconds and the bar: the width is a class (a page writes no style, SEC-02)
  #show() {
    const row = this.querySelector('.meter-row');
    if (!row) return;
    const total = Math.max(this.#estimate, 1);
    const now = Math.min(this.#elapsed(), total);
    const pct = now <= 0 ? 0 : Math.min(100, Math.max(2, Math.round((now * 100) / total)));
    const fill = row.querySelector('.mfill');
    if (fill) { fill.className = 'mfill'; fill.classList.add('meter-w-' + pct); }
    const text = (this.dataset.meterTpl || '').replace('{value}', String(now)).replace('{max}', String(total));
    row.setAttribute('aria-valuenow', String(now));
    row.setAttribute('aria-valuemax', String(total));
    row.setAttribute('aria-valuetext', text);
    const label = row.querySelector('.meter-text');
    if (label) label.textContent = text;
  }

  #fail(code) {
    this.querySelector('.meter-row')?.setAttribute('hidden', '');
    const all = [...this.querySelectorAll('[data-err]')];
    const one = all.find((e) => e.dataset.err === code && code !== '') || all.find((e) => e.dataset.err === '');
    if (one) one.hidden = false;
  }
}

customElements.define('b-wake', BWake);
