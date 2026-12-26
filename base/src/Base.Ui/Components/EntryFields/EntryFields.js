// <b-scores> (ScoreSet): in each score (ScoreField) in it the slider and the number say the same; only the number is posted. The scores give their average to the total, until the person sets the total; the key beside its label takes the average again.
// Without this script the number works alone (EntryFields.css hides the slider).

/** A typed score as a number: a comma and a point are the same; NaN when it is none, 0 when it is empty. */
export const read = (text) => Number(String(text).trim().replace(',', '.'));

/** A score as the reader writes it ("8,2" where the page is German); empty for none. */
export const write = (n, lang) => (n > 0 ? n.toLocaleString(lang || undefined, { maximumFractionDigits: 2, useGrouping: false }) : '');

/** The average of the scores that are given (0, empty and nonsense are none), in steps of the total's field; null when there is none. */
export function average(scores, step) {
  const given = scores.map(read).filter((n) => n > 0);
  if (!given.length) return null;
  return Number((Math.round(given.reduce((a, b) => a + b, 0) / given.length / step + 1e-9) * step).toFixed(2));
}

const lang = () => document.documentElement.lang;
const numberOf = (box) => box?.querySelector('input[data-score]');

function pull(box) {      // the slider follows the number
  const range = box.querySelector('input[type=range]'), n = read(numberOf(box).value) || 0;
  if (!range) return;
  range.value = n;
  range.style.setProperty('--p', Math.min(100, Math.max(0, n / Number(range.max) * 100)) + '%');
}

function total(set, own) {
  const field = set.querySelector('input[data-score=total]');
  if (!field) return;
  const box = field.closest('.score-field'), kept = box.querySelector('input[type=hidden]');
  if (own !== undefined) kept.value = own ? '1' : '0';
  const mean = average([...set.querySelectorAll('input[data-score=part]')].map((i) => i.value), Number(field.dataset.step) || 1);
  if (kept.value !== '1' && mean !== null) field.value = write(mean, lang());
  box.querySelector('[data-score-auto]').hidden = kept.value !== '1' || mean === null;
  box.querySelector('[data-score-mean]').hidden = kept.value === '1' || mean === null;
}

const tell = (field, ...types) => { for (const type of types) field.dispatchEvent(new Event(type, { bubbles: true })); };

if (typeof customElements !== 'undefined') {
  customElements.define('b-scores', class extends HTMLElement {
    #stop = null;
    #held = null;          // the slider under the finger: its score before, whether the form was told, whether the browser took the finger for scrolling

    connectedCallback() {
      this.#stop = new AbortController();
      const on = (type, run) => this.addEventListener(type, run, { signal: this.#stop.signal });
      on('input', (e) => {
        const box = e.target instanceof HTMLInputElement ? e.target.closest('.score-field') : null, number = numberOf(box);
        if (!number || (e.target.type === 'range' && this.#held?.number === number && this.#held.gone)) return;
        if (e.target.type === 'range') number.value = write(Number(e.target.value), lang()); else pull(box);
        total(this, number.dataset.score === 'total' ? number.value.trim() !== '' : undefined);
      });
      on('change', (e) => {      // the slider has no name of its own: its number tells the form
        if (!(e.target instanceof HTMLInputElement) || e.target.type !== 'range') return;
        const number = numberOf(e.target.closest('.score-field'));
        if (!number || (this.#held?.number === number && this.#held.gone)) return;
        if (this.#held) this.#held.told = true;
        tell(number, 'change');
      });
      // a finger that lands on a slider to scroll the page moves the knob first; when the browser takes the finger for scrolling, the score is as before
      on('pointerdown', (e) => {
        const number = e.target instanceof HTMLInputElement && e.target.type === 'range' ? numberOf(e.target.closest('.score-field')) : null;
        this.#held = number && { number, before: number.value, told: false, gone: false };
      });
      on('pointercancel', () => {
        const held = this.#held;
        if (!held || held.gone) return;
        held.gone = true;
        if (held.number.value === held.before) return;
        held.number.value = held.before;
        pull(held.number.closest('.score-field'));
        total(this);
        if (held.told) tell(held.number, 'change');
      });
      on('keydown', (e) => {      // the arrow keys step the number, as in every number field
        const field = e.target instanceof HTMLInputElement && e.target.dataset.score ? e.target : null, way = e.key === 'ArrowUp' ? 1 : e.key === 'ArrowDown' ? -1 : 0;
        if (!field || !way || e.isComposing) return;
        e.preventDefault();
        const step = Number(field.dataset.step) || 1;
        field.value = write(Math.min(Number(field.dataset.max), Math.max(0, Math.round(((read(field.value) || 0) + way * step) / step) * step)), lang());
        tell(field, 'input', 'change');
      });
      on('click', (e) => {
        const key = e.target instanceof Element ? e.target.closest('[data-score-auto]') : null, number = key && numberOf(key.closest('.score-field'));
        if (!number) return;
        total(this, false);
        number.focus();
        tell(number, 'change');
      });
    }

    disconnectedCallback() { this.#stop?.abort(); }
  });
}
