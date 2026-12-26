// <b-tripane>: a row with data-pane asks for the part it opens and puts it into the third area (.a3, the one named place), never a page; the step follows (s2), and a way back with data-step only turns the step.
// Where the third area takes the place of the second (up to 1250 px of window) opening it is a step of the history (Step.js, decision 1067): Back, a swipe and the phone's key lead to the list, not off the page.
// Without script every one of these is a plain link; so is a row whose part could not be had, at its next press.
import { askPart } from './Swap.js';
import { opened } from './Step.js';

const single = matchMedia('(max-width: 1250px)');
const plain = (e) => e.button === 0 && !e.ctrlKey && !e.metaKey && !e.shiftKey && !e.altKey;

class BTriPane extends HTMLElement {
  #on = (e) => this.#press(e);
  #asked = 0;
  #layer = null;      // the third area as a step of the history

  connectedCallback() {
    this.addEventListener('click', this.#on);
    // a reload on the step: its entry is there already
    const back = this.querySelector('.a3 [data-step]');
    if (single.matches && this.classList.contains('s2') && history.state?.baseStep && back) this.#layer = opened({ el: this, close: () => this.#step(Number(back.dataset.step)), url: location.href, adopt: true, under: back.href });
  }

  disconnectedCallback() { this.removeEventListener('click', this.#on); }

  #step(n) { this.classList.remove('s0', 's1', 's2'); this.classList.add('s' + n); }

  async #press(e) {
    if (!plain(e)) return;
    const back = e.target.closest('[data-step]');
    if (back) {
      e.preventDefault();
      this.#step(Number(back.dataset.step));
      if (this.#layer?.open) this.#layer.done(); else history.replaceState(history.state, '', back.href);
      this.#layer = null;
      return;
    }
    const link = e.target.closest('a[data-pane], .tickrow[data-pane] a.tickrow-body');
    if (!link) return;
    const named = link.closest('[data-pane]');
    if (new URL(named.dataset.pane, location.href).origin !== location.origin) return;
    e.preventDefault();
    const was = this.classList.contains('s1') ? 1 : this.classList.contains('s2') ? 2 : 0;
    for (const row of this.querySelectorAll('.a2 .tickrow.current')) row.classList.remove('current');
    link.closest('.tickrow')?.classList.add('current');
    if (single.matches && was !== 2) this.#layer = opened({ el: this, close: () => this.#step(was), url: link.href });
    this.#step(2);
    const turn = ++this.#asked;
    try {
      const part = await askPart(named.dataset.pane);
      if (turn !== this.#asked || !part) return;
      const into = this.querySelector('.a3 > .tri-scroll');
      into.replaceChildren(part);
      into.scrollTop = 0;
      if (this.#layer?.open) this.#layer.show(this, link.href); else history.replaceState(history.state, '', link.href);
    } catch {
      if (turn !== this.#asked) return;
      link.closest('.tickrow')?.classList.remove('current');
      this.#step(was);
      this.#layer?.done();
      this.#layer = null;
      delete named.dataset.pane;
    }
  }
}

customElements.define('b-tripane', BTriPane);
