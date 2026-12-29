// <b-print>: a button that opens the browser's print (decision 951, PrintButton.cs). The server writes the button as it stays (decision 878); without script the stylesheet hides it.
class BPrint extends HTMLElement {
  #print = () => {
    this.closest('[popover]')?.hidePopover?.();          // a menu is not printed
    window.print();
  };

  connectedCallback() {
    const button = this.querySelector('button');
    if (!button) return;
    button.addEventListener('click', this.#print);
  }

  disconnectedCallback() { this.querySelector('button')?.removeEventListener('click', this.#print); }
}

customElements.define('b-print', BPrint);
