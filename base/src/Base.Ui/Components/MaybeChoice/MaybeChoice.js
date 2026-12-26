// <b-maybe>: a segmented choice that may be empty (FormSegmented.NoneKey, decision 1044). A second press on the chosen part, or Space on it, takes the choice back: the hidden radio button "none" of the same name is chosen instead,
// and a change event says so, as for every choice. Without this script that radio button is there to be seen.
class BMaybe extends HTMLElement {
  #was = null;
  #click = (e) => {
    const radio = e.target;
    if (!(radio instanceof HTMLInputElement) || radio.type !== 'radio') return;
    const none = this.querySelector('.maybe-none input');
    if (radio === this.#was && radio !== none) { none.checked = true; this.#was = none; none.dispatchEvent(new Event('change', { bubbles: true })); }
    else this.#was = radio;
  };

  connectedCallback() {
    this.#was = this.querySelector('input:checked');
    this.addEventListener('click', this.#click);
  }

  disconnectedCallback() { this.removeEventListener('click', this.#click); }
}
customElements.define('b-maybe', BMaybe);
