// <b-phone class="p-bars">: the phone's status bar and navigation (decision 851). The server wrote both and they work without this (a tap on the status bar opens the notices by its popovertarget, Home is a link, Open apps a popover);
// this adds the pull down: a finger that starts on the status bar or on the head of the home screen and moves down opens the notices panel from the top. What Back, Home and Open apps do with the open programs is Switch.js's.

import { PHONE } from './PhoneShell.js';
import { statusMarks } from './PhoneStatus.js';

const PULL = 56;               // px a finger moves down before the panel opens

class BPhone extends HTMLElement {
  #start = null;
  #swallow = false;

  #battery = null;      // the BatteryManager, when the browser has one (never made up)

  connectedCallback() {
    document.addEventListener('pointerdown', this.#down);
    document.addEventListener('click', this.#click, true);
    document.addEventListener('pointerdown', this.#push);
    this.#marks();
  }

  // the connection and the battery at the right of the status bar (decision 852): what the device says, else (the catalogue's demo) what the server wrote in data-battery and data-online; nothing else is shown.
  // The server wrote the marks as they stand (decision 878): nothing appears here. A battery this page does not have yet goes into a cookie and is written from the next page on
  #marks() {
    const sys = this.querySelector('.tray-sys');
    if (!sys) return;
    const fixedB = sys.dataset.battery, fixedO = sys.dataset.online;
    const show = () => {
      const b = this.#battery;
      const marks = statusMarks({
        level: fixedB !== undefined ? Number(fixedB) / 100 : b ? b.level : null,
        charging: fixedB !== undefined ? false : !!b?.charging,
        online: fixedO !== undefined ? fixedO === '1' : navigator.onLine,
      });
      const net = sys.querySelector('.tray-net'), batt = sys.querySelector('.tray-batt');
      if (net) {
        net.classList.toggle('off', marks.link === 'off');
        net.setAttribute('aria-label', (marks.link === 'off' ? sys.dataset.offlineLabel : sys.dataset.onlineLabel) ?? '');
      }
      if (!batt || !marks.battery) return;
      if (fixedB === undefined) document.cookie = `b_battery=${marks.battery.percent}${marks.battery.charging ? 'c' : ''}; Path=/; Max-Age=2592000; SameSite=Lax${location.protocol === 'https:' ? '; Secure' : ''}`;
      if (batt.hidden) return;
      batt.style.setProperty('--lvl', marks.battery.percent + '%');
      batt.classList.toggle('low', marks.battery.low);
      batt.classList.toggle('charging', marks.battery.charging);
      batt.setAttribute('aria-label', (sys.dataset.batteryLabel ?? '').replace('{n}', String(marks.battery.percent)));
    };
    this.#show = show;
    show();
    addEventListener('online', show);
    addEventListener('offline', show);
    if (fixedB === undefined && typeof navigator.getBattery === 'function') {
      navigator.getBattery().then((b) => {
        this.#battery = b;
        for (const t of ['levelchange', 'chargingchange']) b.addEventListener(t, show);
        show();
      }).catch(() => {});
    }
  }

  #show = null;

  disconnectedCallback() {
    removeEventListener('online', this.#show);
    removeEventListener('offline', this.#show);
    document.removeEventListener('pointerdown', this.#down);
    document.removeEventListener('click', this.#click, true);
    document.removeEventListener('pointerdown', this.#push);
    this.#stop();
  }

  // the panel's head or its grip pushed up closes it (a tap on the grip does too, without this)
  #push = (e) => {
    const panel = e.target instanceof Element && matchMedia(PHONE).matches ? e.target.closest('.p-grip, .p-head')?.closest('.d-notices') : null;
    if (!panel) return;
    const y = e.clientY, id = e.pointerId;
    const move = (m) => { if (m.pointerId === id && y - m.clientY > PULL) { stop(); panel.hidePopover?.(); } };
    const stop = () => { removeEventListener('pointermove', move); removeEventListener('pointerup', stop); removeEventListener('pointercancel', stop); };
    addEventListener('pointermove', move);
    addEventListener('pointerup', stop);
    addEventListener('pointercancel', stop);
  };

  #down = (e) => {
    if (!matchMedia(PHONE).matches || this.#start || (e.pointerType === 'mouse' && e.button !== 0)) return;
    if (!(e.target instanceof Element) || !e.target.closest('.p-status, .launcher .l-top')) return;
    if (document.querySelector(':popover-open')) return;
    this.#start = { id: e.pointerId, x: e.clientX, y: e.clientY };
    addEventListener('pointermove', this.#move);
    addEventListener('pointerup', this.#stop);
    addEventListener('pointercancel', this.#stop);
  };

  #move = (e) => {
    const s = this.#start;
    if (!s || e.pointerId !== s.id) return;
    const dy = e.clientY - s.y;
    if (dy < PULL || dy < Math.abs(e.clientX - s.x)) return;
    this.#stop();
    this.#swallow = true;                                   // the click that ends the pull must not toggle the panel again
    setTimeout(() => { this.#swallow = false; }, 400);
    document.getElementById('d-notices')?.showPopover();
  };

  #stop = () => {
    this.#start = null;
    removeEventListener('pointermove', this.#move);
    removeEventListener('pointerup', this.#stop);
    removeEventListener('pointercancel', this.#stop);
  };

  #click = (e) => {
    if (this.#swallow && e.target instanceof Element && e.target.closest('.p-status')) { e.preventDefault(); e.stopPropagation(); }
  };
}

customElements.define('b-phone', BPhone);
