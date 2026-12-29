// <b-sheet id>: the sheet over its page (decision 732). The server wrote it, and kit.css shows it by :target, so without script a link to #id opens it and the scrim (a link to #) closes it. This script adds what a
// link cannot: Escape closes it; the focus goes into the sheet when it opens and back to the link that opened it (else the link with the same address, else the main part) when it closes; the rest of the page is inert
// while it is open; the page keeps its scroll place (a link to # would jump to the top); closing by the scrim or the close link goes one step back in the history when the sheet was opened from this page (so Back never
// reopens it); and a form of <b-swap> inside it closes it before its parts are swapped (close()). A sheet stands outside the swapped parts.
const FOCUSABLE = 'input:not([type=hidden]):not([disabled]), textarea:not([disabled]), select:not([disabled]), button:not([disabled]), a[href]:not(.qa-scrim), [tabindex]:not([tabindex="-1"])';

let opener = null;          // the link that opened the sheet this person is in
let openerHref = null;      // its address, to find the link again when the page under it was swapped
let place = null;           // the scroll place when it opened
let stepped = false;        // the open was a step of this page's history, so closing may step back
let closing = false;        // close() was asked and the address has not changed yet: a new copy of the sheet must not open

const plain = (event) => !(event.button || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey);

// the click on a link to a fragment that names a sheet (captured before the browser moves on); a click with a modifier or another button opens it elsewhere and changes nothing here
document.addEventListener('click', (event) => {
  if (!plain(event)) return;
  const link = event.target instanceof Element ? event.target.closest('a[href^="#"]') : null;
  const id = link && link.getAttribute('href').slice(1);
  const sheet = id ? document.getElementById(id) : null;
  if (sheet?.localName !== 'b-sheet') return;
  opener = link; openerHref = link.getAttribute('href'); place = [scrollX, scrollY]; stepped = true;
  // open it inside the tap itself: a phone shows its keyboard only for a focus made during the person's gesture, and hashchange comes after it (the field was focused, the keyboard stayed shut)
  event.preventDefault();
  link.closest('[popover]')?.hidePopover();      // a line of a "⋮" that opens a sheet: the menu goes, else it lies over the sheet
  location.hash = '#' + id;
  scrollTo(place[0], place[1]);          // the fragment must not move the page under the sheet
  sheet.openNow?.();
}, true);

function back() {
  let to = opener?.isConnected ? opener : null;
  if (!to && openerHref) to = [...document.querySelectorAll(`a[href="${CSS.escape(openerHref)}"]`)].find((a) => !a.closest('b-sheet')) ?? null;
  if (!to) { to = document.getElementById('main') ?? document.querySelector('main'); if (to && !to.hasAttribute('tabindex')) to.setAttribute('tabindex', '-1'); }
  to?.focus({ preventScroll: true });
}

class BSheet extends HTMLElement {
  #off = [];
  #open = false;
  #inert = [];

  connectedCallback() {
    const on = (target, name, fn) => { target.addEventListener(name, fn); this.#off.push(() => target.removeEventListener(name, fn)); };
    on(window, 'hashchange', () => this.#sync());
    on(window, 'popstate', () => this.#sync());
    on(this, 'click', (event) => this.#close(event));
    on(document, 'keydown', (event) => { if (event.key === 'Escape' && this.#open && !event.defaultPrevented) { event.preventDefault(); this.close(); } });
    this.#sync();
  }

  disconnectedCallback() {
    for (const off of this.#off) off();
    this.#off = [];
    this.#release();
  }

  #targeted() { return !!this.id && location.hash === '#' + this.id; }

  /** Shows the sheet at once when the address names it (the click of its opener calls it, so the focus lands inside the person's tap). */
  openNow() { this.#sync(); }

  #sync() {
    const now = this.#targeted();
    if (!now) closing = false;
    if (now && closing) return;
    if (now === this.#open) return;
    this.#open = now;
    if (now) {
      this.setAttribute('aria-modal', 'true');
      this.#lift();
      this.#hold();
      // the field to type in first, else the card itself; at popstate the browser has not shown :target yet (the card is still display: none and takes no focus), so it is asked again on the next frame
      const into = () => (this.querySelector('[autofocus]') ?? [...this.querySelectorAll(FOCUSABLE)].find((el) => !el.closest('.sheet-head')) ?? this.querySelector('.qa-card'))?.focus({ preventScroll: true });
      into();
      if (!this.contains(document.activeElement)) requestAnimationFrame(() => { if (this.#open && !this.contains(document.activeElement)) into(); });
    } else {
      this.removeAttribute('aria-modal');
      this.#release();
      back();
      if (place) { const [x, y] = place; scrollTo(x, y); requestAnimationFrame(() => scrollTo(x, y)); }
      opener = null; openerHref = null; place = null; stepped = false;
    }
  }

  // a sheet of a window (the filters of a list in it): it lies over the whole window, not only over the part of it that scrolls
  #lift() {
    if (!this.closest('dialog')) return;
    this.popover = 'manual';
    this.showPopover();
  }

  // the rest of the page cannot be reached while the sheet is open: every sibling along the way from the sheet up to the body is inert
  #hold() {
    for (let node = this; node.parentElement && node !== document.body; node = node.parentElement)
      for (const sibling of node.parentElement.children) if (sibling !== node && !sibling.inert) { sibling.inert = true; this.#inert.push(sibling); }
  }

  #release() {
    if (this.popover) { if (this.matches(':popover-open')) this.hidePopover(); this.popover = null; }
    for (const node of this.#inert) node.inert = false;
    this.#inert = [];
  }

  // the scrim and the close link are links to #: with script they leave the sheet the quiet way
  #close(event) {
    const link = event.target instanceof Element ? event.target.closest('a[href="#"]') : null;
    if (!link || event.defaultPrevented || !plain(event)) return;
    event.preventDefault();
    this.close();
  }

  /** Closes the sheet now (Escape, the scrim, a good post of a form inside it). */
  close() {
    if (!this.#open) return;
    this.#open = false;
    this.removeAttribute('aria-modal');
    this.#release();
    closing = true;
    if (stepped && history.length > 1) history.back();
    else {
      // the sheet was the address the page was opened at: take the fragment away without a jump
      const x = scrollX, y = scrollY;
      location.hash = '';
      history.replaceState(history.state, '', location.pathname + location.search);
      closing = false;
      scrollTo(x, y);
    }
    back();
    if (place) { const [x, y] = place; scrollTo(x, y); requestAnimationFrame(() => scrollTo(x, y)); }
    opener = null; place = null; stepped = false;
  }
}

customElements.define('b-sheet', BSheet);
