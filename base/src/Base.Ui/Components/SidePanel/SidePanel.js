// <b-panel>: what the side panel does with script (CODE-06). The panel is already a page: the close link is the address without it. This takes the focus into the panel when it opens (a field in its foot first,
// as in 0.x) and lets Escape follow the close link. It sends and changes nothing.
class BPanel extends HTMLElement {
  #onKey = (e) => {
    if (e.key !== 'Escape' || e.defaultPrevented || document.querySelector('.dialog[open], .dd-list, details[open] > .menu')) return;
    this.querySelector('a.side-panel-x')?.click();
  };

  connectedCallback() {
    const panel = this.querySelector('.side-panel');
    if (!panel || panel.classList.contains('held')) return;       // a panel held in a box (the catalogue) takes nothing from the page
    (panel.querySelector('.side-panel-foot input, .side-panel-foot textarea') || panel).focus({ preventScroll: true });
    document.addEventListener('keydown', this.#onKey);
  }

  disconnectedCallback() {
    document.removeEventListener('keydown', this.#onKey);
  }
}

customElements.define('b-panel', BPanel);
