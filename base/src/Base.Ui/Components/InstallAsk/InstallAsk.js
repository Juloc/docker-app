// <b-install hidden>: asks once whether the app shall be installed (decision 970). The browser tells that it could (beforeinstallprompt); its own dialog comes only after the press on "Install", as the browser demands it.
const KEY = 'base.install';
const answered = () => { try { return localStorage.getItem(KEY) !== null; } catch { return true; } };      // no storage: it would ask at every load, so it never does
const remember = (what) => { try { localStorage.setItem(KEY, what); } catch { /* nothing to keep it in */ } };

class BInstall extends HTMLElement {
  #offer = null;

  connectedCallback() {
    if (window.parent !== window || answered() || matchMedia('(display-mode: standalone), (max-width: 599px)').matches) return;
    addEventListener('beforeinstallprompt', this.#can);
    addEventListener('appinstalled', this.#done);
    this.addEventListener('click', this.#press);
  }

  disconnectedCallback() {
    removeEventListener('beforeinstallprompt', this.#can);
    removeEventListener('appinstalled', this.#done);
  }

  #can = (e) => { e.preventDefault(); this.#offer = e; this.hidden = false; };
  #done = () => { remember('yes'); this.hidden = true; };

  #press = (e) => {
    const act = e.target.closest?.('button[data-act]')?.dataset.act;
    if (!act) return;
    remember(act);
    this.hidden = true;
    if (act === 'yes') this.#offer?.prompt();
    this.#offer = null;
  };
}
customElements.define('b-install', BInstall);
