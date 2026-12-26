// what a script does to the bar of a Meter (Meter.cs): set its share in either form (decision 953). A share is a class of whole percent (form A) or how many of the twenty segments are filled (form B), never a style (SEC-02).
export function setShare(row, percent) {
  const fill = row.querySelector('.mfill');
  if (fill) { fill.className = 'mfill'; fill.classList.add('meter-w-' + percent); return; }
  const filled = percent <= 0 ? 0 : percent >= 100 ? 20 : Math.min(19, Math.max(1, Math.round(percent / 5)));
  row.querySelectorAll('.mseg').forEach((s, i) => s.classList.toggle('f', i < filled));
}

// <b-meter>: an inline meter (Meter.Inline, decision 1032). A script writes a new value into a finished page with two attributes and nothing else: data-value (the share in percent, 0 to 100; empty: no value)
// and data-text (the words). The element was complete from the server; it only follows.
if (globalThis.customElements && !customElements.get('b-meter')) {
  customElements.define('b-meter', class extends HTMLElement {
    static observedAttributes = ['data-value', 'data-text'];

    attributeChangedCallback() {
      const words = this.querySelector(':scope > .meter-text');
      const pct = this.querySelector(':scope > .meter-pct');
      if (!words || !pct) return;
      const follows = words.textContent === pct.textContent;      // the words were the percent: they stay the percent
      const raw = this.getAttribute('data-value');
      if (raw !== null) {
        const number = raw.trim() === '' ? NaN : Number(raw);
        const none = !Number.isFinite(number);
        const value = none ? 0 : Math.min(100, Math.max(0, number));
        const share = Math.round(value);
        pct.textContent = none ? '\u2013' : share + ' %';
        setShare(this, value > 0 ? Math.max(2, share) : 0);
        this.setAttribute('aria-valuenow', share);
        const danger = !none && this.hasAttribute('data-danger') && value >= Number(this.getAttribute('data-danger'));
        const warn = !none && !danger && this.hasAttribute('data-warn') && value >= Number(this.getAttribute('data-warn'));
        if (this.hasAttribute('data-danger') || this.hasAttribute('data-warn')) {     // an own tone of the server has neither: it stays
          this.classList.toggle('danger', danger);
          this.classList.toggle('warn', warn);
        }
      }
      const text = this.getAttribute('data-text');
      const none = raw !== null && pct.textContent === '\u2013';
      const say = none ? '\u2013' : text ?? (follows ? pct.textContent : words.textContent);
      words.textContent = say;
      const name = this.getAttribute('data-name');
      this.title = say;
      this.setAttribute('aria-valuetext', say);
      this.setAttribute('aria-label', name ? name + ': ' + say : say);
    }
  });
}
