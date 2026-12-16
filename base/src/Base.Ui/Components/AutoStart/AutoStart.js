// <b-autostart>: submits the one form inside it when the page is there (CODE-06). Without this script the form waits for a press.
class BAutoStart extends HTMLElement {
  connectedCallback() {
    if (this.dataset.paused) return;
    // an installed app opens the hub's sign-in in a window of its own, and only on a press of the person (<b-hubwindow>, decision 749)
    if (this.querySelector('b-hubwindow') && window.top === window
      && (['standalone', 'minimal-ui', 'fullscreen'].some((m) => matchMedia(`(display-mode: ${m})`).matches) || navigator.standalone === true)) return;
    // once per page load; a person who comes back with the browser's back button gets the page as it was and is not sent on again
    queueMicrotask(() => this.querySelector('form')?.requestSubmit());
  }
}
customElements.define('b-autostart', BAutoStart);
