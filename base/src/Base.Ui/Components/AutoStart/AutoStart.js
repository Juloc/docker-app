// <b-autostart>: submits the one form inside it when the page is there (CODE-06). Without this script the form waits for a press.
class BAutoStart extends HTMLElement {
  connectedCallback() {
    if (this.dataset.paused) return;
    // once per page load; a person who comes back with the browser's back button gets the page as it was and is not sent on again
    queueMicrotask(() => this.querySelector('form')?.requestSubmit());
  }
}
customElements.define('b-autostart', BAutoStart);
