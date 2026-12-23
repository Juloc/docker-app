// <b-steptimeline>: the five steps of an update (StepTimeline.cs). While the update runs the element asks the page's own server (data-poll, a path of this origin) for the same view as JSON every 2 seconds and
// changes class names and text only (textContent, never markup: SEC-02, SEC-05); the page was written with every step and every line, so nothing is added or removed and nothing changes size. An answer with another number
// of steps or lines than the page has (the update itself changed) reads the page again once. When the view says done or failed the last answer is drawn, the polling stops, and the page reads itself again once so
// the server's own words stand. A failed request is asked again; a 404 stops it.
import { reloadOnce } from './stream-plan.js';

const EVERY_MS = 2000;
const CLASS = { wait: 'wait', running: 'run', done: 'ok', failed: 'fail' };
const LINE = { wait: 'wait', done: 'ok', failed: 'fail' };

const local = (p) => {
  if (typeof p !== 'string' || !p.startsWith('/') || p.startsWith('//') || p.includes('\\')) return null;
  const u = new URL(p, location.origin);
  return u.origin === location.origin ? u.pathname + u.search : null;
};

const time = (state, s, untimed) => (untimed || state === 'wait' ? '\u2013' : `${Math.floor(Math.max(0, s) / 60)}:${String(Math.max(0, s) % 60).padStart(2, '0')}`);

class BStepTimeline extends HTMLElement {
  #stopped = false;

  connectedCallback() {
    const poll = local(this.dataset.poll);
    if (poll && this.dataset.state === 'running') this.#loop(poll);
  }

  disconnectedCallback() { this.#stopped = true; }

  async #loop(poll) {
    while (this.isConnected && !this.#stopped) {
      try {
        const u = new URL(poll, location.origin);
        const r = await fetch(u, { method: 'GET', credentials: 'same-origin', cache: 'no-store', headers: { Accept: 'application/json' } });
        if (r.status === 404) return;
        if (!r.ok) throw new Error('status ' + r.status);
        const j = await r.json();
        if (!this.#paint(j)) { this.#again(poll); return; }
        if (j.state === 'done' || j.state === 'failed') { this.#again(poll); return; }
      } catch { /* the app is away for a moment: ask again */ }
      await new Promise((res) => setTimeout(res, EVERY_MS));
    }
  }

  #again(poll) { if (reloadOnce(sessionStorage, location.pathname + ':timeline:' + poll)) location.reload(); }

  // classes and text from the view; false when the page has other steps or lines than the answer
  #paint(j) {
    const items = [...this.querySelectorAll('li.ud-step')];
    if (!j || !Array.isArray(j.steps) || j.steps.length !== items.length) return false;
    for (let i = 0; i < items.length; i++) {
      const li = items[i], s = j.steps[i];
      if (!s || li.dataset.step !== s.key) return false;
      const rows = [...li.querySelectorAll('.ud-lines > li')];
      if (!Array.isArray(s.lines) || s.lines.length !== rows.length) return false;
    }
    this.dataset.state = String(j.state || '');
    for (let i = 0; i < items.length; i++) {
      const li = items[i], s = j.steps[i];
      const cls = CLASS[s.state] || 'wait';
      li.className = 'ud-step ' + cls;
      if (cls === 'run') li.setAttribute('aria-current', 'step'); else li.removeAttribute('aria-current');
      const t = li.querySelector('.ud-time');
      if (t) t.textContent = time(s.state, Number(s.seconds) || 0, s.untimed === true);
      const what = li.querySelector('.ud-what');
      if (what) what.textContent = String(s.what ?? '');
      [...li.querySelectorAll('.ud-lines > li')].forEach((row, k) => {
        const l = s.lines[k];
        row.className = LINE[l.state] || 'wait';
        const words = row.lastElementChild;
        if (words) words.textContent = String(l.text ?? '');
      });
      this.#meter(li, s.meter);
    }
    const result = this.querySelector('.ud-result');
    if (result) {
      result.className = 'ud-result' + (j.state === 'done' ? ' ok' : j.state === 'failed' ? ' fail' : '');
      result.setAttribute('role', j.state === 'failed' ? 'alert' : 'status');
      result.textContent = String(j.result ?? '');
    }
    return true;
  }

  #meter(li, m) {
    const dl = li.querySelector('.ud-dl');
    if (!dl || !m) return;
    const done = Math.max(0, Number(m.done) || 0), total = Math.max(0, Number(m.total) || 0);
    const pct = total > 0 ? Math.min(100, Math.round((done / total) * 100)) : 0;
    const fill = dl.querySelector('.mfill');
    if (fill) { fill.className = 'mfill'; fill.classList.add('meter-w-' + (pct > 0 ? Math.max(2, pct) : 0)); }
    const row = dl.querySelector('.meter-row');
    if (row) { row.setAttribute('aria-valuenow', String(pct)); row.setAttribute('aria-valuetext', pct + ' %'); }
    const text = dl.querySelector('.ud-dl-t');
    if (text) text.textContent = (this.dataset.tPart || '').replace('{done}', String(done)).replace('{total}', String(total)).replace('{unit}', String(m.unit ?? '')).trim();
  }
}

customElements.define('b-steptimeline', BStepTimeline);
