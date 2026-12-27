// <b-push>: the switch "Push on this device" (decision 403, CODE-06). The browser's PushManager is script, so this is the one part whose control exists only with script: without it the label stays hidden and the page
// is the list of the devices with a form to remove each (PAGE-01). The server's markup works around it; this module asks for the permission of the browser, makes the subscription with the PUBLIC key of the app (the door
// gives it; the app's private key never leaves the server) and posts the endpoint and the two keys of the browser to the doors of this origin with the header X-Base: 1 (SEC-04). No word of a person lives here: every message
// comes from a data- attribute the server wrote (I18N-01), and nothing is made into markup (SEC-05).
import { word } from './dom.js';

const toBytes = (text) => {
  const plain = text.replace(/-/g, '+').replace(/_/g, '/');
  return Uint8Array.from(atob(plain.padEnd(Math.ceil(plain.length / 4) * 4, '=')), (c) => c.charCodeAt(0));
};
const toText = (buffer) => btoa(String.fromCharCode(...new Uint8Array(buffer))).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');

/** A refusal of a door: the code of its error. */
class Refused extends Error {
  constructor(status, body) { super(body?.error || 'failed'); this.status = status; this.body = body; }
}

async function post(url, body) {
  const response = await fetch(url, { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Base': '1' }, body: JSON.stringify(body ?? {}), credentials: 'same-origin' });
  const text = await response.text();
  let json = null;
  try { json = text ? JSON.parse(text) : null; } catch { /* not JSON: no body to read */ }
  if (!response.ok) throw new Refused(response.status, json);
  return json;
}

class Denied extends Error {}

class BPush extends HTMLElement {
  #busy = false;
  #onChange = () => this.#toggle();

  get #box() { return this.querySelector('.push-go'); }

  connectedCallback() {
    // no push here: the switch stays (nothing on a loaded page goes away), turns itself back and says so when it is pressed
    if (!('serviceWorker' in navigator) || !('PushManager' in window) || !('Notification' in window)) { this.#box.addEventListener('change', () => { this.#box.checked = false; this.#say(word(this, 'unavailable')); }); return; }
    this.#box.addEventListener('change', this.#onChange);
    this.#sync();
  }

  disconnectedCallback() { this.#box?.removeEventListener('change', this.#onChange); }

  #say(text) {
    const msg = this.querySelector('.push-msg');
    msg.textContent = text || '';
    msg.hidden = !text;
  }

  #wordFor(error) {
    if (error instanceof Denied) return word(this, 'denied');
    const code = error instanceof Refused ? error.message : '';
    if (code === 'too_many') return word(this, 'wait');
    if (code === 'push.limit') return word(this, 'limit');
    if (code === 'push.taken') return word(this, 'taken');
    if (code === 'push.unavailable') return word(this, 'unavailable');
    return word(this, 'failed');
  }

  async #subscription() {
    const registration = await navigator.serviceWorker.getRegistration();
    return registration ? registration.pushManager.getSubscription() : null;
  }

  /** The switch shows what this browser has: a subscription and the permission. A denied permission cannot be asked again from here: the switch is off, and a press says why (no line appears by itself). */
  async #sync() {
    try {
      const sub = await this.#subscription();
      this.#box.checked = !!sub && Notification.permission === 'granted';
      if (this.dataset.offer !== undefined) this.hidden = this.#box.checked;
    } catch { /* the switch stays off */ }
  }

  async #toggle() {
    if (this.#busy) return;
    this.#busy = true;
    const box = this.#box;
    const wanted = box.checked;
    box.disabled = true;
    this.#say(word(this, 'busy'));
    try {
      if (wanted) await this.#turnOn(); else await this.#turnOff();
      if (this.dataset.offer !== undefined) { this.#say(wanted ? word(this, 'on') : ''); return; }      // the desk with its open apps stays as it is
      location.reload();           // the account page lists the devices now
    } catch (error) {
      box.checked = !wanted;
      this.#say(error?.name === 'AbortError' ? '' : this.#wordFor(error));
    } finally {
      this.#busy = false;
      box.disabled = false;
    }
  }

  async #turnOn() {
    // the permission is asked first, in the gesture of the person
    if (await Notification.requestPermission() !== 'granted') throw new Denied();
    const registration = await navigator.serviceWorker.ready;
    const { key } = await post(this.dataset.key);
    let sub = await registration.pushManager.getSubscription();
    // a subscription made for another key of the server (the pair was replaced) cannot be used: start again
    if (sub && sub.options.applicationServerKey && toText(sub.options.applicationServerKey) !== key) { await sub.unsubscribe(); sub = null; }
    sub = sub || await registration.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: toBytes(key) });
    const json = sub.toJSON();
    try {
      await post(this.dataset.subscribe, { endpoint: json.endpoint, p256dh: json.keys?.p256dh, auth: json.keys?.auth });
    } catch (error) {
      await sub.unsubscribe().catch(() => {});        // the server did not take it: the browser keeps no subscription the server does not know
      throw error;
    }
  }

  async #turnOff() {
    const sub = await this.#subscription();
    if (!sub) return;
    await post(this.dataset.unsubscribe, { endpoint: sub.endpoint }).catch((error) => { if (!(error instanceof Refused && error.status === 404)) throw error; });
    await sub.unsubscribe().catch(() => {});
  }
}

customElements.define('b-push', BPush);
