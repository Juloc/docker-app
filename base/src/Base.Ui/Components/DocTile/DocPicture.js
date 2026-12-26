// <b-page>: the page picture of a DocTile or DocFolder. A picture that cannot be loaded is taken away, so the quiet card with its file icon shows and never the browser's broken picture. The markup is already a page without script.
class BPage extends HTMLElement {
  connectedCallback() {
    const img = this.querySelector(':scope > img');
    if (!img) return;
    // a picture that failed before this module ran is complete and has no size
    if (img.complete && !img.naturalWidth) img.hidden = true;
    else img.addEventListener('error', () => { img.hidden = true; }, { once: true });
  }
}

customElements.define('b-page', BPage);
