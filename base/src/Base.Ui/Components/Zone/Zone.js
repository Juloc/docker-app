// <b-zone>: tells the server the zone of this device, once (CODE-06). Without this script nothing happens and the person's times are in the installation's zone. The element names the address, the field and the session's token; the
// zone is posted in the background only when the browser's zone is not the one the server already knows (data-known), and not again in this tab for a zone that was tried (a refused zone would otherwise repeat on every page).
class BZone extends HTMLElement {
  connectedCallback() {
    let zone = '';
    try { zone = Intl.DateTimeFormat().resolvedOptions().timeZone || ''; } catch { return; }
    if (!zone || zone === this.dataset.known) return;
    try {
      if (sessionStorage.getItem('b-zone') === zone) return;
      sessionStorage.setItem('b-zone', zone);
    } catch { /* no session storage: it is tried on this page only */ }
    const { action, field, tokenName, token } = this.dataset;
    if (!action || !field || !tokenName || !token) return;
    fetch(action, { method: 'POST', body: new URLSearchParams({ [tokenName]: token, [field]: zone }), redirect: 'manual', credentials: 'same-origin' }).catch(() => {});
  }
}

customElements.define('b-zone', BZone);
