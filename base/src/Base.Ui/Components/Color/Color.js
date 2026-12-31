// <b-color>: what the colour choice of 0.x (colorPicker()) did beyond the form that already works without script (CODE-06).
//  - A swatch that is chosen shows its colour at once on the page: --accent-person is set on the root element, as the person's own stylesheet sets it after saving (COLOR-01). The app's own colour
//    takes the variable away again.
//  - The free colour opens the device's own picker (the native colour input does that by itself); while it is moved the page follows, and a preset swatch is unticked.
//  - Choosing a preset puts the free colour back to what it was, so the form posts exactly one choice (the server reads a changed free colour as the choice).
// The form stays the one that sends the choice: nothing is sent from here.
const HEX = /^#[0-9a-f]{6}$/i;

class BColor extends HTMLElement {
  #root = document.documentElement;
  #onChange = (e) => this.#changed(e);
  #onInput = (e) => this.#moved(e);

  connectedCallback() {
    this.addEventListener('change', this.#onChange);
    this.addEventListener('input', this.#onInput);
  }

  disconnectedCallback() {
    this.removeEventListener('change', this.#onChange);
    this.removeEventListener('input', this.#onInput);
  }

  #free() { return this.querySelector('input[type="color"]'); }

  #preview(value) {
    if (this.hasAttribute('data-apart')) return;                          // the colour of a thing (ColorChoice.Apart), not of the pages
    if (value && HEX.test(value)) this.#root.style.setProperty('--accent-person', value.toLowerCase());
    else this.#root.style.removeProperty('--accent-person');
  }

  #changed(e) {
    const input = e.target;
    if (input.type === 'radio' && input.name === 'accent') {
      const free = this.#free(), was = this.querySelector('input[name="accent_custom_was"]');
      if (free && was) free.value = was.value;                          // the free colour is no longer a second choice
      this.#preview(input.value);
      this.querySelector('.swatch-pick.on')?.classList.remove('on');
      this.querySelector('.swatch-dot.free.chosen')?.classList.remove('chosen');
    }
  }

  #moved(e) {
    const input = e.target;
    if (input.type !== 'color') return;
    for (const radio of this.querySelectorAll('input[type="radio"]')) radio.checked = false;
    this.#preview(input.value);
    input.closest('.swatch-pick')?.classList.add('on');
    input.closest('.swatch-pick')?.querySelector('.swatch-dot')?.classList.add('chosen');
  }
}

customElements.define('b-color', BColor);
