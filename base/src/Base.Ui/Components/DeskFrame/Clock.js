// <b-clock data-zone="Europe/Berlin">Sun 22 Nov 14:05</b-clock>: the date and time of the taskbar (decision 500). The server writes them in the zone it knows for the person; a person whose device has not told its zone yet would so see the
// installation's zone (UTC). This sets the text again, at once and then every minute, in the zone of data-zone (the person's choice, or the zone their device told), and in the zone of this device when there is none. Without script the
// server's text stays. The words are made by Intl, never from markup (SEC-05).
class BClock extends HTMLElement {
  #timer = 0;
  #date = null;
  #time = null;

  connectedCallback() {
    this.#tick();
    this.closest('.d-cal')?.querySelector('.d-cal-nav[hidden]')?.removeAttribute('hidden');      // the month's arrows need this script
  }

  disconnectedCallback() {
    clearTimeout(this.#timer);
  }

  #formats() {
    const lang = document.documentElement.lang || undefined;
    let zone = this.dataset.zone || undefined;
    try { new Intl.DateTimeFormat(lang, { timeZone: zone }); } catch { zone = undefined; }      // a zone this browser does not know: the device's
    const long = this.hasAttribute('data-long');      // the glance on a phone's home: the weekday and the month in full (decision 852)
    this.#date = new Intl.DateTimeFormat(lang, { timeZone: zone, weekday: long ? 'long' : 'short', day: 'numeric', month: long ? 'long' : 'short' });
    this.#time = new Intl.DateTimeFormat(lang, { timeZone: zone, hour: '2-digit', minute: '2-digit', second: this.hasAttribute('data-seconds') ? '2-digit' : undefined, hourCycle: 'h23' });
    if (long && this.hasAttribute('data-seconds')) this.#date = new Intl.DateTimeFormat(lang, { timeZone: zone, weekday: 'long', day: 'numeric', month: 'long' });
  }

  #tick = () => {
    if (!this.#date) this.#formats();
    const now = new Date();
    const time = this.querySelector(':scope > b'), date = this.querySelector(':scope > span');
    if (time && date) { time.textContent = this.#time.format(now); date.textContent = this.#date.format(now); }      // the time over the date (the tray)
    else this.textContent = this.#date.format(now) + ' ' + this.#time.format(now);
    this.#timer = setTimeout(this.#tick, this.hasAttribute('data-seconds') ? 1000 - now.getMilliseconds() + 20 : 60000 - (now.getSeconds() * 1000 + now.getMilliseconds()) + 50);
  };
}

customElements.define('b-clock', BClock);

// the month of the clock's calendar card (DeskCalendar): the arrows show the month before or after, "Today" the current one again; the table is drawn with createElement and textContent (SEC-05), the month's name by Intl
document.addEventListener('click', (e) => {
  const step = e.target.closest?.('.d-cal [data-cal]');
  if (!step) return;
  const card = step.closest('.d-cal');
  const table = card.querySelector('.d-calt');
  const body = table?.querySelector('tbody');
  if (!table || !body) return;
  const y0 = +table.dataset.year, m0 = +table.dataset.month, d0 = +table.dataset.day;
  const by = +step.dataset.cal;
  const at = by === 0 ? { y: y0, m: m0 } : (() => { const cur = new Date(+(card.dataset.y ?? y0), +(card.dataset.m ?? m0) - 1 + by, 1); return { y: cur.getFullYear(), m: cur.getMonth() + 1 }; })();
  card.dataset.y = String(at.y);
  card.dataset.m = String(at.m);
  const title = card.querySelector('.d-cal-t');
  if (title) title.textContent = new Intl.DateTimeFormat(document.documentElement.lang || undefined, { month: 'long', year: 'numeric' }).format(new Date(at.y, at.m - 1, 1));
  const lead = (new Date(at.y, at.m - 1, 1).getDay() + 6) % 7, days = new Date(at.y, at.m, 0).getDate();
  const rows = [];
  for (let w = 0; w * 7 - lead < days; w++) {
    const tr = document.createElement('tr');
    for (let i = 0; i < 7; i++) {
      const n = w * 7 + i - lead + 1, td = document.createElement('td');
      if (n >= 1 && n <= days) {
        td.textContent = String(n);
        if (at.y === y0 && at.m === m0 && n === d0) { td.className = 'today'; td.setAttribute('aria-current', 'date'); }
      }
      tr.append(td);
    }
    rows.push(tr);
  }
  body.replaceChildren(...rows);
});
