// <b-job>: a job's panel with script (decision 679). The live region swaps the panel's markup when the app's registry says a step moved, which puts a new <b-job> in and takes the old one out. A new one that says "done" reads the page
// again (the page then shows the next step or the result); one that says "running" asks its region again every 3 seconds, so a stream that is late or lost costs a few seconds and nothing else. A panel that is already "done" when
// the page loads does nothing (no reload loop). Without script the panel's own refresh does the same, slower (JobPanel.cs).
//
// A job with steps (decision 785, data-poll on the element): the panel asks the app's part for the events after its last seq (long poll: the part waits up to 25 seconds for a new one), folds them like StepJob.cs does (a step's state, its
// part-progress, the bar from the weighted share of the steps), and writes only text (textContent) and class names (SEC-05, SEC-02). A gap event shows "<what> – back in about N s" with a running clock and the bar stands still; while the
// app is away or the connection is lost the part is asked again every 2 seconds, and the first answer continues exactly where the job is. When the job ended the page reads itself again: the server then writes the end (green or the reason).
const STEP_MS = 3000;
const RETRY_MS = 2000;
const WAIT_S = 25;
import { reloadOnce, runsAgain } from './stream-plan.js';
import { setShare } from './Meter.js';

// the page reads itself again once per job at most (sessionStorage), so a job that stays "done" in what the server writes can never make a reload loop
const again = (key) => { if (reloadOnce(sessionStorage, key)) location.reload(); };
const first = new WeakSet(document.querySelectorAll('b-job'));     // the panels the page was written with
// a soft page change writes a page too: its panels are named before they are put in (SoftNav.js), so a finished one does not reload
document.addEventListener('base:page-new', (e) => { for (const panel of e.detail.querySelectorAll('b-job')) first.add(panel); });

class BJob extends HTMLElement {
  #tick = null;

  #seq = 0;
  #done = false;
  #gap = null;       // { what, until } (ms)
  #clock = null;
  #seen = false;     // the page was written while the job ran

  connectedCallback() {
    if (this.dataset.poll) { this.#steps(); return; }
    const state = () => this.querySelector('[data-job]')?.dataset.job;
    const key = location.pathname + ':' + (this.id || this.querySelector('[data-job]')?.id || 'job');
    if (state() === 'done' && !first.has(this)) { again(key); return; }
    if (state() !== 'running') return;
    runsAgain(sessionStorage, key);      // a run seen running is a new one: its end is shown again, however soon after the last
    this.#tick = setInterval(() => {
      const region = this.closest('b-region');
      if (!region || state() !== 'running') { this.#stop(); return; }
      if (typeof region.refresh === 'function') region.refresh();
    }, STEP_MS);
  }

  disconnectedCallback() { this.#stop(); this.#done = true; }

  #stop() {
    if (this.#tick) { clearInterval(this.#tick); this.#tick = null; }
    if (this.#clock) { clearInterval(this.#clock); this.#clock = null; }
  }

  // ---- a job with steps ----

  #steps() {
    const poll = local(this.dataset.poll);
    if (!poll) return;
    this.#seq = Number(this.dataset.seq) || 0;
    this.#seen = true;
    if (this.dataset.gapWhat) this.#gap = { what: this.dataset.gapWhat, until: Date.now() + (Number(this.dataset.gapLeft) || 0) * 1000 };
    this.#clock = setInterval(() => this.#showGap(), 1000);
    this.#loop(poll);
  }

  async #loop(poll) {
    let polled = false;
    while (this.isConnected && !this.#done) {
      const began = Date.now();
      try {
        const u = new URL(poll, location.origin);
        if (u.origin !== location.origin) { this.#done = true; return; }   // the poll part is of this origin only
        u.searchParams.set('since', String(this.#seq));
        u.searchParams.set('wait', String(WAIT_S));
        const r = await fetch(u, { method: 'GET', credentials: 'same-origin', cache: 'no-store', headers: { Accept: 'application/json' } });
        if (r.status === 404) { this.#done = true; if (polled) again(poll); return; }          // the job is gone: the page says so (a part that never answered, as in the catalogue, is left alone)
        if (!r.ok) throw new Error('status ' + r.status);
        const j = await r.json();
        polled = true;
        this.#lost(false);
        const age = typeof j.now === 'string' ? Date.parse(j.now) : NaN;
        for (const e of Array.isArray(j.events) ? j.events : []) this.#apply(e, age);
        this.#paint();
        if (this.#done) { this.#stop(); if (this.#seen) again(poll); return; }
        if (!(Array.isArray(j.events) && j.events.length) && Date.now() - began < 1000) await sleep(RETRY_MS);   // an answer that does not wait must not make a tight loop
      } catch {
        if (!this.isConnected) return;
        this.#lost(true);               // the app is away (a gap) or the line is lost: ask again in 2 seconds, from the same seq
        await sleep(RETRY_MS);
      }
    }
  }

  #items() { return [...this.querySelectorAll('li.ap-step')]; }

  #apply(e, serverNow) {
    if (!e || typeof e !== 'object' || !(e.seq > this.#seq)) return;     // an event seen twice changes nothing
    this.#seq = e.seq;
    if (e.kind === 'gap') {
      const age = Number.isFinite(serverNow) && e.at ? Math.max(0, (serverNow - Date.parse(e.at)) / 1000) : 0;
      this.#gap = { what: String(e.gapWhat || ''), until: Date.now() + Math.max(0, (Number(e.gapSeconds) || 0) - age) * 1000 };
      return;
    }
    this.#gap = null;
    const li = e.step ? this.#items().find((x) => x.dataset.step === e.step) : null;
    if (e.kind === 'step' && li && e.stepState) {
      li.dataset.state = e.stepState;
      if (e.stepState === 'done' && Number(li.dataset.total) > 0) li.dataset.done = li.dataset.total;
    } else if (e.kind === 'progress' && li) {
      if (li.dataset.state === 'waiting') li.dataset.state = 'running';
      li.dataset.done = String(Math.max(0, Number(e.done) || 0));
      li.dataset.total = String(Math.max(0, Number(e.total) || 0));
      li.dataset.unit = String(e.unit || '');
    } else if (e.kind === 'end') this.#done = true;
  }

  // the steps, the headline, the bar and the gap line, from the state the events left in the list
  #paint() {
    const items = this.#items();
    let all = 0, got = 0, now = null;
    for (const li of items) {
      const st = li.dataset.state, w = Number(li.dataset.weight) || 1, total = Number(li.dataset.total) || 0, done = Number(li.dataset.done) || 0;
      const frac = st === 'done' || st === 'skipped' ? 1 : st === 'running' && total > 0 ? Math.min(1, done / total) : 0;
      all += w; got += w * frac;
      if (st === 'running') now = li;
      const cls = st === 'done' || st === 'skipped' ? 'ok' : st === 'running' ? 'run' : st === 'failed' ? 'fail' : 'wait';
      if (!li.classList.contains(cls)) {
        li.classList.remove('ok', 'run', 'wait', 'fail');
        li.classList.add(cls);
        if (cls === 'run') li.setAttribute('aria-current', 'step'); else li.removeAttribute('aria-current');
        const mark = li.querySelector('.ap-mark');
        mark.replaceChildren();
        const tpl = cls === 'run' ? null : this.querySelector(cls === 'fail' ? 'template[data-alert]' : cls === 'ok' ? 'template[data-check]' : 'template[data-none]');
        if (cls === 'run') mark.append(document.createElement('i')); else if (tpl) mark.append(tpl.content.cloneNode(true));
      }
      const state = li.querySelector('.ap-state');
      if (state) {
        state.textContent = st === 'running' && total > 0
          ? (this.dataset.tPart || '').replace('{done}', String(done)).replace('{total}', String(total)).replace('{unit}', li.dataset.unit || '').trim()
          : st === 'done' ? this.dataset.tOk : st === 'skipped' ? this.dataset.tSkip : st === 'running' ? this.dataset.tRun : st === 'failed' ? this.dataset.tFail : this.dataset.tWait;
      }
    }
    const head = this.querySelector('.job-step');
    if (head && now) head.textContent = now.querySelector('.ap-name')?.textContent || '';
    const pct = all > 0 ? Math.round((got / all) * 100) : 0;
    const row = this.querySelector('.meter-row');
    if (row) {
      setShare(row, pct > 0 ? Math.max(2, pct) : 0);
      row.setAttribute('aria-valuenow', String(pct));
      row.setAttribute('aria-valuetext', pct + ' %');
      const label = row.querySelector('.meter-text');
      if (label) label.textContent = pct + ' %';
    }
    this.#showGap();
  }

  // "<what> – back in about N s": the clock runs by itself between two answers; at 0 it says "any moment now"
  #showGap() {
    const line = this.querySelector('.job-gap');
    if (!line) return;
    if (!this.#gap) { line.hidden = true; return; }
    const left = Math.ceil((this.#gap.until - Date.now()) / 1000);
    const tpl = left > 0 ? this.dataset.tGap : this.dataset.tSoon;
    line.textContent = (tpl || '').replace('{what}', this.#gap.what).replace('{n}', String(Math.max(left, 0)));
    line.hidden = false;
  }

  // a lost line without a gap says so; during a gap the gap line already tells why nothing arrives
  #lost(on) {
    const line = this.querySelector('.job-lost');
    if (line) line.hidden = !(on && !this.#gap);
  }
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

const local = (p) => {
  if (typeof p !== 'string' || !p.startsWith('/') || p.startsWith('//') || p.includes('\\')) return null;
  const u = new URL(p, location.origin);
  return u.origin === location.origin ? u.pathname + u.search : null;
};

customElements.define('b-job', BJob);
