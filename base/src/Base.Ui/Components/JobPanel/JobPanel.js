// <b-job>: a job's panel with script (decision 679). The live region swaps the panel's markup when the app's registry says a step moved, which puts a new <b-job> in and takes the old one out. A new one that says "done" reads the page
// again (the page then shows the next step or the result); one that says "running" asks its region again every 3 seconds, so a stream that is late or lost costs a few seconds and nothing else. A panel that is already "done" when
// the page loads does nothing (no reload loop). Without script the panel's own refresh does the same, slower (JobPanel.cs).
const STEP_MS = 3000;
const first = new WeakSet(document.querySelectorAll('b-job'));     // the panels the page was written with

class BJob extends HTMLElement {
  #tick = null;

  connectedCallback() {
    const state = () => this.querySelector('[data-job]')?.dataset.job;
    if (state() === 'done' && !first.has(this)) { location.reload(); return; }
    if (state() !== 'running') return;
    this.#tick = setInterval(() => {
      const region = this.closest('b-region');
      if (!region || state() !== 'running') { this.#stop(); return; }
      if (typeof region.refresh === 'function') region.refresh();
    }, STEP_MS);
  }

  disconnectedCallback() { this.#stop(); }

  #stop() {
    if (this.#tick) { clearInterval(this.#tick); this.#tick = null; }
  }
}

customElements.define('b-job', BJob);
