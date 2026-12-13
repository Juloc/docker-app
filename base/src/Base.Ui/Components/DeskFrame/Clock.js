// <b-clock data-zone="Europe/Berlin">Sun 22 Nov 14:05</b-clock>: the date and time of the taskbar (decision 500). The server writes them in the zone it knows for the person; a person whose device has not told its zone yet would so see the
// installation's zone (UTC). This sets the text again, at once and then every minute, in the zone of data-zone (the person's choice, or the zone their device told), and in the zone of this device when there is none. Without script the
// server's text stays. The words are made by Intl, never from markup (SEC-05).
class BClock extends HTMLElement {
  #timer = 0;
  #date = null;
  #time = null;

  connectedCallback() {
    this.#tick();
  }

  disconnectedCallback() {
    clearTimeout(this.#timer);
  }

  #formats() {
    const lang = document.documentElement.lang || undefined;
    let zone = this.dataset.zone || undefined;
    try { new Intl.DateTimeFormat(lang, { timeZone: zone }); } catch { zone = undefined; }      // a zone this browser does not know: the device's
    this.#date = new Intl.DateTimeFormat(lang, { timeZone: zone, weekday: 'short', day: 'numeric', month: 'short' });
    this.#time = new Intl.DateTimeFormat(lang, { timeZone: zone, hour: '2-digit', minute: '2-digit', hourCycle: 'h23' });
  }

  #tick = () => {
    if (!this.#date) this.#formats();
    const now = new Date();
    this.textContent = this.#date.format(now) + ' ' + this.#time.format(now);
    this.#timer = setTimeout(this.#tick, 60000 - (now.getSeconds() * 1000 + now.getMilliseconds()) + 50);
  };
}

customElements.define('b-clock', BClock);
