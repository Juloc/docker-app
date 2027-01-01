// <b-installkey>: the key "Install" of the settings (decision 1174). The browser tells that it could (beforeinstallprompt) and opens its own question only after a press. Without its word (Firefox, or the app is on this device already) the
// press shows how it is done: the words stand in the page, written by the server.
class BInstallkey extends HTMLElement {
  #offer = null;

  connectedCallback() {
    addEventListener('beforeinstallprompt', this.#can);
    this.addEventListener('click', this.#press);
  }

  disconnectedCallback() { removeEventListener('beforeinstallprompt', this.#can); }

  #can = (e) => { e.preventDefault(); this.#offer = e; };

  #press = (e) => {
    if (!e.target.closest?.('button[data-install]')) return;
    const how = this.querySelector('[data-install-how]');
    // in the middle: at the lower edge a phone's bar lies over it
    const say = () => { how.hidden = false; how.scrollIntoView({ block: 'center' }); };
    how.hidden = true;
    if (this.#offer === null) say();
    this.#offer?.prompt().catch(say);
    this.#offer = null;
  };
}
customElements.define('b-installkey', BInstallkey);
