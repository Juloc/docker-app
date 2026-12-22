// <b-viewsize> stands round the size slider of the list bar's view panel and the "Apply" button under it. Without this script the button sends the bar's form; with it a change of the slider (a step chosen, a key
// released) sends the form at once and the button is hidden (the form is the one the server wrote, so the page the answer shows is the same as after the button).
class BViewSize extends HTMLElement {
  #off = [];

  connectedCallback() {
    const input = this.querySelector('input[type="range"]');
    const form = input?.form;
    if (!input || !form) return;
    for (const b of this.querySelectorAll('[type="submit"]')) b.hidden = true;
    const send = () => form.requestSubmit();
    input.addEventListener('change', send);
    this.#off.push(() => input.removeEventListener('change', send));
  }

  disconnectedCallback() {
    this.#off.forEach((off) => off());
    this.#off = [];
    for (const b of this.querySelectorAll('[type="submit"]')) b.hidden = false;
  }
}

customElements.define('b-viewsize', BViewSize);
