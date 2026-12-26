// <b-whenpick>: an optional day and time (WhenPick.cs). The day is the base's date picker (<b-date>) over its own input; the time's visible input gives its name to a hidden one, so that a suggestion can be
// left out of the post (disabled) while the visible field stays usable. Contract for an app: el.suggest({day, time}), el.reset(), the bubbling event "whenpick" {day, time} after a choice by hand.
import { initial, choose, suggest, view, quickDay } from './WhenPickPlan.js';

const pad = (n) => String(n).padStart(2, '0');
const today = () => { const now = new Date(); return `${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}`; };

class BWhenPick extends HTMLElement {
  #day = null;
  #time = null;      // the field the person sees
  #post = null;      // the hidden input that carries the time
  #state = null;
  #start = null;
  #painting = false;

  connectedCallback() {
    if (this.#state) return;
    this.#day = this.querySelector('.wp-day input[name]');
    this.#time = this.querySelector('.wp-time input');
    if (!this.#day || !this.#time) return;
    this.#post = document.createElement('input');
    this.#post.type = 'hidden';
    this.#post.name = this.#time.name;
    this.#time.removeAttribute('name');
    this.#time.after(this.#post);
    this.#start = [this.#day.value, this.#time.value];
    this.#state = initial(...this.#start);
    this.addEventListener('change', (e) => {
      if (this.#painting) return;
      if (e.target === this.#day) this.#chose('day', this.#day.value);
      else if (e.target === this.#time) this.#chose('time', this.#time.value);
    });
    this.addEventListener('click', (e) => {
      const quick = e.target.closest('[data-quick]'), clear = e.target.closest('[data-wp-clear]');
      if (quick) this.#chose('day', quickDay(quick.dataset.quick, today()));
      else if (clear) { this.#chose(clear.dataset.wpClear, ''); (clear.dataset.wpClear === 'time' ? this.#time : this.querySelector('.bd-text, .wp-day input'))?.focus(); }
    });
    this.closest('form')?.addEventListener('reset', () => setTimeout(() => this.reset()));
    this.#paint();
    customElements.whenDefined('b-date').then(() => this.#paint());
  }

  suggest(read) {
    if (!this.#state) return;
    this.#state = suggest(this.#state, read);
    this.#paint();
  }

  reset() {
    if (!this.#state) return;
    this.#state = initial(...this.#start);
    this.#paint();
  }

  #chose(field, value) {
    this.#state = choose(this.#state, field, value);
    const shown = this.#paint();
    this.dispatchEvent(new CustomEvent('whenpick', { bubbles: true, detail: { day: shown.day.value || null, time: shown.time.value || null } }));
  }

  #paint() {
    const shown = view(this.#state, today());
    this.#painting = true;
    if (this.#day.value !== shown.day.value) {
      this.#day.value = shown.day.value;
      this.#day.dispatchEvent(new Event('change', { bubbles: true }));      // the date picker shows it
    }
    this.#painting = false;
    this.#day.disabled = !shown.day.posted;
    for (const seen of this.querySelectorAll('.bd-text, .bd-key')) seen.disabled = false;          // what is not posted can still be chosen
    if (this.#time.value !== shown.time.value) this.#time.value = shown.time.value;
    this.#post.value = shown.time.value;
    this.#post.disabled = !shown.time.posted;
    for (const field of ['day', 'time']) {
      const box = this.querySelector('.wp-' + field);
      box.classList.toggle('has', !!shown[field].value);
      box.querySelector('.wp-x').hidden = !shown[field].value;
    }
    this.querySelector('.wp-none').hidden = !!shown.time.value;
    for (const chip of this.querySelectorAll('[data-quick]')) chip.setAttribute('aria-pressed', String(shown.day.value === quickDay(chip.dataset.quick, today())));
    return shown;
  }
}

customElements.define('b-whenpick', BWhenPick);
