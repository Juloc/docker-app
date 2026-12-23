// <b-updates data-poll="/updates/self">: keeps the updates key of the taskbar and the sheet over the screen current (DeskUpdates, decision 903). It asks ONE address of this server, never an update agent or another app (the browser has no way
// to them): every few seconds while something runs, else every five minutes and when the page comes back into view. While the desk's own server restarts the address does not answer: the sheet stays as it was and the asking goes on; when the
// update is through, the page is loaded again, because its files are new. The answer is taken by type only, and shown by property and textContent (SEC-05). Without script the server's own picture of the moment stays.
const BUSY = 3000, IDLE = 5 * 60 * 1000, LEAVE = 2500;

const share = (v) => (typeof v === 'number' && Number.isFinite(v) ? Math.round(Math.min(1, Math.max(0, v)) * 100) : null);

/** the server's answer in a fixed shape: { count, running: 0..100 or null, self: { from, to, step, fraction: 0..100, done } or null }, or null when it is none */
export function clean(d) {
  if (d === null || typeof d !== 'object') return null;
  const count = Number.isInteger(d.count) && d.count >= 0 ? Math.min(d.count, 999) : 0;
  const s = d.self !== null && typeof d.self === 'object' ? d.self : null;
  const word = (v) => (typeof v === 'string' ? v.slice(0, 40) : '');
  return { count, running: share(d.running), self: s && { from: word(s.from), to: word(s.to), step: Number.isInteger(s.step) ? Math.min(4, Math.max(0, s.step)) : 0, fraction: share(s.fraction) ?? 0, done: s.done === true } };
}

if (typeof HTMLElement !== 'undefined') {
  class BUpdates extends HTMLElement {
    #timer = 0;
    #busy = false;
    #leaving = false;

    connectedCallback() {
      this.#busy = !this.querySelector('.du-sheet')?.hidden || !!document.querySelector('.du-ring:not([hidden])');
      if (!this.dataset.poll) return;
      document.addEventListener('visibilitychange', this.#seen);
      this.#next();
    }

    disconnectedCallback() {
      clearTimeout(this.#timer);
      document.removeEventListener('visibilitychange', this.#seen);
    }

    #seen = () => { if (!document.hidden) { clearTimeout(this.#timer); this.#ask(); } };

    #next() { clearTimeout(this.#timer); this.#timer = setTimeout(() => this.#ask(), this.#busy ? BUSY : IDLE); }

    async #ask() {
      if (!document.hidden && !this.#leaving) {
        try {
          const r = await fetch(this.dataset.poll, { credentials: 'same-origin', headers: { 'X-Base': '1', Accept: 'application/json' }, signal: AbortSignal.timeout(8000) });
          const d = r.ok ? clean(await r.json()) : null;
          if (d) this.show(d, true);
        } catch { /* the server is restarting or the network is away: what shows stays, the next question comes */ }
      }
      if (this.isConnected) this.#next();
    }

    /** shows a state (the shape of clean()); <live>: it came from the server, so a finished update loads the page again */
    show(d, live = false) {
      this.#busy = d.running !== null || d.self !== null;
      const key = document.querySelector('.du-key');
      if (key) {
        key.hidden = d.count === 0 && d.running === null;
        const n = key.querySelector('.du-n'), ring = key.querySelector('.du-ring');
        n.textContent = String(d.count);
        n.hidden = d.count === 0;
        ring.hidden = d.running === null;
        ring.style.setProperty('--ring-p', String(d.running ?? 0));
      }
      const sheet = this.querySelector('.du-sheet');
      const was = !sheet.hidden;
      if (d.self?.done && live && this.#seenDone(d.self.to)) { sheet.hidden = true; this.#busy = d.running !== null; return; }      // this page was loaded again for this update already
      sheet.hidden = !d.self;
      if (!d.self) { if (live && was) location.reload(); return; }
      sheet.classList.toggle('done', d.self.done);
      sheet.querySelector('.du-from').textContent = d.self.from;
      sheet.querySelector('.du-to').textContent = d.self.to;
      sheet.querySelector('.du-pic').style.setProperty('--ring-p', String(d.self.done ? 100 : d.self.fraction));
      [...sheet.querySelectorAll('.du-steps > li')].forEach((li, i) => { li.className = d.self.done || i < d.self.step ? 'ok' : i === d.self.step ? 'run' : ''; });
      if (d.self.done && live && !this.#leaving) {
        this.#leaving = true;
        try { sessionStorage.setItem('base.desk.updated', d.self.to); } catch { return; }      // a browser that keeps nothing: the person loads the page, never a circle of reloads
        setTimeout(() => location.reload(), LEAVE);
      }
    }

    #seenDone(to) { try { return sessionStorage.getItem('base.desk.updated') === to; } catch { return false; } }
  }

  customElements.define('b-updates', BUpdates);
}
