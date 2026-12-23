// <b-deferred>: a part of a page that arrives right after the page (PERF-01, PERF-02). The element holds a skeleton of a fixed height; this script fetches the part, from this origin only,
// and puts it in the skeleton's place. A failure keeps the room (the box stays as tall as it was) and says so with a button to try again. Without script the element holds a plain link to the
// part's own address (Deferred.css, Deferred.cs). The words come from the server (data-failed, data-retry).
import { h, fragment, word, icon, styled } from './dom.js';

const LIMIT_MS = 20000;

class BDeferred extends HTMLElement {
  #run = null;

  connectedCallback() {
    if (this.dataset.state === 'done') return;                  // moved around the page after it arrived: nothing to do
    this.#load();
  }

  disconnectedCallback() {
    // the browser stops the part with the page, or with the element: a request nobody waits for is dropped
    if (this.#run) { this.#run.abort(); this.#run = null; }
  }

  async #load() {
    if (this.#run) return;
    const control = new AbortController();
    this.#run = control;
    this.dataset.state = 'loading';
    const box = this.querySelector('.deferred-box');
    if (box) box.classList.remove('failed');
    try {
      const address = new URL(this.dataset.src, location.href);
      if (address.origin !== location.origin) throw new Error('a part comes from this server only');
      const answer = await fetch(address, {
        credentials: 'same-origin',
        headers: { 'X-Base-Part': '1', Accept: 'text/html' },
        signal: AbortSignal.any([control.signal, AbortSignal.timeout(LIMIT_MS)]),
      });
      if (!answer.ok) throw new Error('status ' + answer.status);
      await styled(answer);
      const markup = await answer.text();
      if (this.#run !== control) return;
      this.#run = null;
      this.replaceChildren(fragment(markup));
      this.dataset.state = 'done';
    } catch (error) {
      if (this.#run !== control) return;                        // stopped on purpose (the element left the page)
      this.#run = null;
      this.#fail();
    }
  }

  #fail() {
    this.dataset.state = 'failed';
    const box = this.querySelector('.deferred-box');
    if (!box) return;
    box.classList.add('failed');
    // a failure of one part is the warning mark and the words in the danger colour, with Try again on the same line (decision 810)
    box.replaceChildren(
      h('div', { class: 'line-error deferred-failed' }, icon(this, 'alert'), h('span', { role: 'alert', text: word(this, 'failed') }),
        h('button', { class: 'btn sm ghost', type: 'button', text: word(this, 'retry') })));
    box.querySelector('button').addEventListener('click', () => {
      // the room is kept while it tries again: the lines of the skeleton come back, the box stays as tall as it was
      box.classList.remove('failed');
      box.replaceChildren(...this.skeletonLines());
      this.#load();
    });
  }

  skeletonLines() {
    return [h('span', { class: 'skeleton title' }), h('span', { class: 'skeleton' }), h('span', { class: 'skeleton short' })];
  }
}

customElements.define('b-deferred', BDeferred);
