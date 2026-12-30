// <b-releasedays>: the days of a week or month under each other (ReleaseHours, ReleaseMonthBoard on a phone). The strip or board above is links to the days, so it works without this script; with it the list opens at the chosen day,
// a press scrolls gently without a step in the history, and the day one is at is marked while one scrolls.
import { still } from './glide.js';
class BReleaseDays extends HTMLElement {
  #still = 0;
  #wait = 0;

  #links = () => this.querySelectorAll('.rk-stick a[href^="#"]');
  #days = () => this.querySelectorAll('.rk-under-day');
  #shown = () => this.querySelector('.rk-under-day')?.offsetParent != null;
  #edge = () => this.querySelector('.rk-stick').getBoundingClientRect().bottom;

  #mark(link) {
    for (const a of this.#links()) if (a !== link) a.removeAttribute('aria-current');
    link?.setAttribute('aria-current', 'date');
  }

  #go(link, gentle) {
    const day = this.querySelector(link.hash);
    if (!day) return;
    this.#still = Date.now() + (gentle ? 800 : 100);
    const stick = this.querySelector('.rk-stick'), top = parseFloat(getComputedStyle(stick).top) || 0;
    scrollTo({ top: scrollY + day.getBoundingClientRect().top - top - stick.offsetHeight - 6, behavior: gentle && !still() ? 'smooth' : 'instant' });
  }

  #onClick = (e) => {
    const link = e.target.closest('.rk-stick a[href^="#"]');
    if (!link || !this.#shown() || e.ctrlKey || e.metaKey || e.shiftKey) return;
    e.preventDefault();
    this.#mark(link);
    this.#go(link, true);
  };

  #onScroll = () => {
    if (this.#wait) return;
    this.#wait = requestAnimationFrame(() => {
      this.#wait = 0;
      if (Date.now() < this.#still || !this.#shown()) return;
      const edge = this.#edge() + 40;
      let at = null;
      for (const day of this.#days()) { if (at && day.getBoundingClientRect().top > edge) break; at = day; }
      if (!at) return;
      const day = at.id.slice(-2).replace(/^0/, '');
      const links = [...this.#links()].filter((a) => a.hash === '#' + at.id);
      this.#mark(links.find((a) => a.querySelector('b, .rk-nr')?.textContent === day) ?? links[0]);      // empty days lead to the next one: the day's own key is the one with its number
    });
  };

  connectedCallback() {
    this.addEventListener('click', this.#onClick);
    addEventListener('scroll', this.#onScroll, { passive: true });
    const chosen = this.querySelector('.rk-stick a[aria-current][href^="#"]');
    if (chosen && !this.classList.contains('rk-from-top') && this.#shown() && !location.hash && scrollY === 0 && this.querySelector(chosen.hash) !== this.#days()[0]) this.#go(chosen, false);
  }

  disconnectedCallback() {
    this.removeEventListener('click', this.#onClick);
    removeEventListener('scroll', this.#onScroll);
    cancelAnimationFrame(this.#wait);
  }
}

customElements.define('b-releasedays', BReleaseDays);
