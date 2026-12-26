// <b-autostart>: submits the one form inside it when the page is there (CODE-06). Without this script the form waits for a press.
class BAutoStart extends HTMLElement {
  connectedCallback() {
    if (this.dataset.paused) return;
    // a visit from another site (PageAttribute.BounceFromOutside, decision 1052) begins nothing by itself: the person presses
    if (new URLSearchParams(location.search).get('_bounced') === '2') return;
    // an installed app opens the hub's sign-in in a window of its own, and only on a press of the person (<b-hubwindow>, decision 749)
    if (this.querySelector('b-hubwindow') && window.top === window
      && (['standalone', 'minimal-ui', 'fullscreen'].some((m) => matchMedia(`(display-mode: ${m})`).matches) || navigator.standalone === true)) return;
    // once per page load; a person who comes back with the browser's back button gets the page as it was and is not sent on again
    // a line that says what waiting means says what is going on from now (decision 1058)
    queueMicrotask(() => {
      const busy = this.querySelector('[data-busy]');
      if (busy) busy.textContent = busy.dataset.busy;
      this.querySelector('form')?.requestSubmit();
    });
  }
}
customElements.define('b-autostart', BAutoStart);
