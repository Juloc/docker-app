// <b-filter>: what the filter sheet of the base does with script (CODE-06). Without it Apply sends every field, an empty one as "name=" and the "All" choice as "name=", which the page reads as no filter (documented on FilterSheet).
// With it the empty fields and the "All" choice are left out of the address when Apply is pressed: they are disabled while the form is sent and enabled again at once, so a page left by the back button is whole.
class BFilter extends HTMLElement {
  #onSubmit = (e) => {
    const off = [];
    for (const el of e.target.elements) {
      if (!el.name || el.disabled) continue;
      const empty = el.value === '' && (el.type === 'number' || el.type === 'text' || el.type === 'search' || (el.type === 'radio' && el.checked));
      if (empty) { el.disabled = true; off.push(el); }
    }
    setTimeout(() => { for (const el of off) el.disabled = false; }, 0);
  };

  connectedCallback() { this.addEventListener('submit', this.#onSubmit); }

  disconnectedCallback() { this.removeEventListener('submit', this.#onSubmit); }
}

customElements.define('b-filter', BFilter);
