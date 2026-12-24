// <b-caltop> (decision 910): the date in the phone's top bar opens the sheet with the small month; without this script it is the link to the date page. The month's arrows carry the sheet's id as fragment, so it opens again.
if (typeof customElements !== 'undefined') {
  customElements.define('b-caltop', class extends HTMLElement {
    #on = (event) => {
      const link = event.target.closest('a[data-sheet]');
      if (!link || event.button || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
      const sheet = document.getElementById(link.dataset.sheet);
      if (!sheet?.showPopover) return;
      event.preventDefault();
      sheet.showPopover();
    };

    connectedCallback() {
      const link = this.querySelector('a[data-sheet]');
      const sheet = link && document.getElementById(link.dataset.sheet);
      if (!sheet?.showPopover) return;
      link.setAttribute('aria-haspopup', 'dialog');
      this.addEventListener('click', this.#on);
      if (location.hash === '#' + sheet.id) {
        history.replaceState(history.state, '', location.pathname + location.search);
        sheet.showPopover();
      }
    }

    disconnectedCallback() { this.removeEventListener('click', this.#on); }
  });
}
