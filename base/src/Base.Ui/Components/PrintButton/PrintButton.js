// <b-print>: a button that opens the browser's print (decision 951, PrintButton.cs). The server writes it hidden: without this script nothing could print, so nothing is drawn.
class BPrint extends HTMLElement {
  #print = () => {
    this.closest('[popover]')?.hidePopover?.();          // a menu is not printed
    window.print();
  };

  connectedCallback() {
    const button = this.querySelector('button');
    if (!button) return;
    this.hidden = false;
    button.addEventListener('click', this.#print);
  }

  disconnectedCallback() { this.querySelector('button')?.removeEventListener('click', this.#print); }
}

customElements.define('b-print', BPrint);
