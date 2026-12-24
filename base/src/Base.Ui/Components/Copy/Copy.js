// <b-copy>: a text and a button that copies it (CODE-06). Without this script the text is selectable with one press (Copy.css) and the button stays hidden. The words (copied, failed) come from data- attributes the server wrote.
import { icon, word } from './dom.js';

const SHOWN_MS = 1800;

class BCopy extends HTMLElement {
  #timer = 0;
  #onClick = () => this.#copy();
  #words = null;      // the key of form B has its word beside the icon; it is put back after "Copied"

  connectedCallback() {
    const button = this.querySelector('.copy-btn');
    if (!button) return;
    this.#words = button.querySelector('span')?.textContent ?? null;
    button.hidden = false;
    this.classList.add('ready');
    button.addEventListener('click', this.#onClick);
  }

  disconnectedCallback() {
    this.querySelector('.copy-btn')?.removeEventListener('click', this.#onClick);
    clearTimeout(this.#timer);
  }

  #select() {
    const text = this.querySelector('.copy-text');
    const range = document.createRange();
    range.selectNodeContents(text);
    const selection = getSelection();
    selection.removeAllRanges();
    selection.addRange(range);
  }

  #show(button, done) {
    const parts = [icon(this, done ? 'check' : 'copy')];
    if (this.#words !== null) parts.push(Object.assign(document.createElement('span'), { textContent: done ? word(this, 'done') : this.#words }));
    button.replaceChildren(...parts);
  }

  async #copy() {
    const button = this.querySelector('.copy-btn');
    const text = this.querySelector('.copy-text').textContent;
    let said = word(this, 'done');
    try { await navigator.clipboard.writeText(text); }
    catch { this.#select(); said = word(this, 'failed'); }          // copying is not allowed here: the text is selected, so the person can copy it by hand
    this.classList.toggle('copied', said === word(this, 'done'));
    const live = this.querySelector('.copy-live') ?? this.appendChild(Object.assign(document.createElement('span'), { className: 'copy-live sr-only', role: 'status' }));
    live.textContent = said;
    this.#show(button, said === word(this, 'done'));
    clearTimeout(this.#timer);
    this.#timer = setTimeout(() => { this.classList.remove('copied'); live.textContent = ''; this.#show(button, false); }, SHOWN_MS);
  }
}

customElements.define('b-copy', BCopy);
