// <b-copy>: a text and a button that copies it (CODE-06). Without this script the text is selectable with one press (Copy.css) and the button stays hidden. The words (copied, failed) come from data- attributes the server wrote.
import { icon, word } from './dom.js';

const SHOWN_MS = 1800;

class BCopy extends HTMLElement {
  #timer = 0;
  #onClick = () => this.#copy();

  connectedCallback() {
    const button = this.querySelector('.copy-btn');
    if (!button) return;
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

  async #copy() {
    const button = this.querySelector('.copy-btn');
    const text = this.querySelector('.copy-text').textContent;
    let said = word(this, 'done');
    try { await navigator.clipboard.writeText(text); }
    catch { this.#select(); said = word(this, 'failed'); }          // copying is not allowed here: the text is selected, so the person can copy it by hand
    this.classList.toggle('copied', said === word(this, 'done'));
    const live = this.querySelector('.copy-live') ?? this.appendChild(Object.assign(document.createElement('span'), { className: 'copy-live sr-only', role: 'status' }));
    live.textContent = said;
    button.replaceChildren(icon(this, said === word(this, 'done') ? 'check' : 'copy'));
    clearTimeout(this.#timer);
    this.#timer = setTimeout(() => { this.classList.remove('copied'); live.textContent = ''; button.replaceChildren(icon(this, 'copy')); }, SHOWN_MS);
  }
}

customElements.define('b-copy', BCopy);
