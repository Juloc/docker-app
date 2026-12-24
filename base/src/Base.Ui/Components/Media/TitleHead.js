// <b-headtext> stands at the end of the text of a title's head, which shows three lines and "More" over the end of the third. How much three lines hold depends on the width, so this script marks a text that fits (.whole):
// then nothing is faded and "More" is not there. Both lie inside the third line, so nothing moves. Without script "More" is always there and does its work (a details element).
class BHeadText extends HTMLElement {
  #watch = null;

  connectedCallback() {
    const text = this.closest('.title-head-text');
    const words = text?.querySelector('p');
    if (!words) return;
    this.#watch = new ResizeObserver(() => { if (!text.querySelector('details[open]')) text.classList.toggle('whole', words.scrollHeight <= words.clientHeight + 1); });
    this.#watch.observe(words);
  }

  disconnectedCallback() { this.#watch?.disconnect(); }
}

customElements.define('b-headtext', BHeadText);
