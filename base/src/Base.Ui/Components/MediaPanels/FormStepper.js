// <b-stepper>: the two round keys beside a number field (FormStepper). A press steps the field and tells the form, as typing does; a key is off at the end of the range. Without this script the field works alone (its keys are not drawn, MediaPanels.css).
class BStepper extends HTMLElement {
  #click = (e) => {
    const key = e.target instanceof Element ? e.target.closest('button[data-step]') : null;
    const field = this.querySelector('input');
    if (!key || !field) return;
    if (Number(key.dataset.step) > 0) field.stepUp(); else field.stepDown();
    field.dispatchEvent(new Event('input', { bubbles: true }));
    field.dispatchEvent(new Event('change', { bubbles: true }));
  };

  #mark = () => {
    const field = this.querySelector('input');
    if (!field) return;
    for (const key of this.querySelectorAll('button[data-step]')) key.disabled = Number(key.dataset.step) > 0 ? Number(field.value) >= Number(field.max) : Number(field.value) <= Number(field.min);
  };

  connectedCallback() { this.addEventListener('click', this.#click); this.addEventListener('input', this.#mark); this.#mark(); }

  disconnectedCallback() { this.removeEventListener('click', this.#click); this.removeEventListener('input', this.#mark); }
}

customElements.define('b-stepper', BStepper);
