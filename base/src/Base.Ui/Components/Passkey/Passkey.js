// <b-passkey>: the passkey ceremony (AUTH-17, CODE-06). The browser's WebAuthn API is script, so this is the one part whose button exists only with script: without it the button stays hidden and the page is the password way and the rest
// of the page (PAGE-01). The server's markup works around it; this module talks to the doors with the own origin and the header X-Base: 1 (SEC-04), turns the base64url members of the options into bytes and the browser's answer back
// into JSON, and goes on. No word of a person lives here: every message comes from a data- attribute the server wrote (I18N-01), and nothing is made into markup (SEC-05).
import { word } from './dom.js';

const toBytes = (text) => {
  const plain = text.replace(/-/g, '+').replace(/_/g, '/');
  return Uint8Array.from(atob(plain.padEnd(Math.ceil(plain.length / 4) * 4, '=')), (c) => c.charCodeAt(0));
};
const toText = (buffer) => btoa(String.fromCharCode(...new Uint8Array(buffer))).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');

const withBytes = (list) => (list || []).map((d) => ({ ...d, id: toBytes(d.id) }));

/** The options of a registration as the browser takes them (the challenge, the user id and the ids to exclude are bytes). */
const creationOptions = (o) => ({ ...o, challenge: toBytes(o.challenge), user: { ...o.user, id: toBytes(o.user.id) }, excludeCredentials: withBytes(o.excludeCredentials) });

/** The options of a sign-in as the browser takes them. */
const requestOptions = (o) => ({ ...o, challenge: toBytes(o.challenge), allowCredentials: withBytes(o.allowCredentials) });

/** The answer of a registration as the server's library reads it. */
const attestation = (c) => ({
  id: c.id, rawId: toText(c.rawId), type: c.type, clientExtensionResults: c.getClientExtensionResults(),
  response: { attestationObject: toText(c.response.attestationObject), clientDataJSON: toText(c.response.clientDataJSON), transports: c.response.getTransports?.() ?? [] },
});

/** The answer of a sign-in as the server's library reads it. */
const assertion = (c) => ({
  id: c.id, rawId: toText(c.rawId), type: c.type, clientExtensionResults: c.getClientExtensionResults(),
  response: {
    authenticatorData: toText(c.response.authenticatorData), clientDataJSON: toText(c.response.clientDataJSON), signature: toText(c.response.signature),
    userHandle: c.response.userHandle ? toText(c.response.userHandle) : null,
  },
});

/** A refusal of a door: the code of its error and the purpose a proof is wanted for. */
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

class BPasskey extends HTMLElement {
  #busy = false;
  #conditional = null;
  #onClick = () => this.#start();

  get #mode() { return this.dataset.mode; }
  get #button() { return this.querySelector('.passkey-go'); }

  connectedCallback() {
    if (this.#mode === 'setup') { this.#setupWay(); return; }
    if (!window.PublicKeyCredential || !navigator.credentials) { this.classList.add('unsupported'); return; }     // no WebAuthn here: the part is not offered, and its room goes
    for (const el of this.querySelectorAll('[hidden]:not(.passkey-msg)')) el.hidden = false;
    this.classList.add('ready');
    this.#button.addEventListener('click', this.#onClick);
    if (this.#mode === 'signin') this.#autofill();
  }

  disconnectedCallback() {
    this.#button?.removeEventListener('click', this.#onClick);
    this.closest('form')?.removeEventListener('submit', this.#onSubmit);
    this.#conditional?.abort();
  }

  /**
   * The first account (decision 802): the form of the step holds the radio "way" (passkey or password), the fields of each way (data-way) and the form's own "Create account". With script the fields of the chosen way show without a post; a press with the passkey chosen
   * makes the passkey first, writes the answer into the form and posts it, so the page finishes the account and shows the recovery codes once. A browser without passkeys takes that way out of the choice.
   */
  #setupWay() {
    const form = this.closest('form');
    if (!form) return;
    const radios = [...form.querySelectorAll('input[name="way"]')];
    const show = () => {
      const chosen = radios.find((r) => r.checked)?.value;
      for (const group of form.querySelectorAll('[data-way]')) group.hidden = group.dataset.way !== chosen;
    };
    if (!window.PublicKeyCredential || !navigator.credentials) {
      this.classList.add('unsupported');
      const password = radios.find((r) => r.value === 'password');
      if (password) password.checked = true;
      const passkey = radios.find((r) => r.value === 'passkey');
      if (passkey) { passkey.checked = false; (passkey.closest('.choice') || passkey).hidden = true; }
      show();
      return;
    }
    this.classList.add('ready');
    for (const radio of radios) radio.addEventListener('change', show);
    show();
    form.addEventListener('submit', this.#onSubmit);
  }

  #onSubmit = async (event) => {
    const form = event.currentTarget;
    const way = form.querySelector('input[name="way"]:checked')?.value;
    if (way !== 'passkey' || form.elements.credential.value) return;       // the password way, or the second post that carries the answer
    event.preventDefault();
    if (this.#busy) return;
    this.#busy = true;
    const go = form.querySelector('button[type="submit"]:not([form])');
    if (go) go.disabled = true;
    this.#say(word(this, 'busy'));
    try {
      const options = await post(this.dataset.begin, { code: form.elements.code.value, user: form.elements.user.value });
      const made = await navigator.credentials.create({ publicKey: creationOptions(options) });
      form.elements.credential.value = JSON.stringify(attestation(made));
      form.submit();
    } catch (error) {
      // the person closed the dialog of the browser: nothing went wrong, nothing is said
      this.#say(error?.name === 'NotAllowedError' || error?.name === 'AbortError' ? '' : this.#wordFor(error));
      this.#busy = false;
      if (go) go.disabled = false;
    }
  };

  #say(text) {
    const msg = this.querySelector('.passkey-msg');
    msg.textContent = text || '';
    msg.hidden = !text;
  }

  #wordFor(error) {
    const code = error instanceof Refused ? error.message : '';
    if (code === 'too_many') return word(this, 'wait');
    if (code === 'passkey.limit') return word(this, 'limit');
    if (code === 'passkey.unavailable') return word(this, 'unavailable');
    return word(this, 'failed');
  }

  async #start() {
    if (this.#busy) return;
    this.#busy = true;
    this.#conditional?.abort();
    this.#button.disabled = true;
    this.#say(word(this, 'busy'));
    try {
      await this.#ceremony();
    } catch (error) {
      // the person closed the dialog of the browser: nothing went wrong, nothing is said
      this.#say(error?.name === 'NotAllowedError' || error?.name === 'AbortError' ? '' : this.#wordFor(error));
      if (this.#mode === 'signin') this.#autofill();
    } finally {
      this.#busy = false;
      this.#button.disabled = false;
    }
  }

  async #ceremony() {
    const mode = this.#mode;
    if (mode === 'invite') {
      // an invitation (decision 788): the options of the link, the new passkey, and then the page's own form is posted: the page finishes the invitation and shows the recovery codes once
      const invited = await post(this.dataset.begin, { token: this.dataset.token });
      const made = await navigator.credentials.create({ publicKey: creationOptions(invited) });
      const form = this.closest('form');
      form.elements.credential.value = JSON.stringify(attestation(made));
      form.submit();
      return;
    }
    const options = await post(this.dataset.begin);
    if (mode === 'add') {
      const created = await navigator.credentials.create({ publicKey: creationOptions(options) });
      const name = this.querySelector('.passkey-name')?.value || '';
      await post(this.dataset.finish, { credential: attestation(created), name });
      location.reload();           // the account page lists it now
      return;
    }
    const got = await navigator.credentials.get({ publicKey: requestOptions(options) });
    await this.#finish(got);
  }

  async #finish(got) {
    const answer = await post(this.dataset.finish, { credential: assertion(got), next: this.dataset.next || undefined });
    location.assign(answer.next || '/');
  }

  /** The autofill of the user name field (conditional UI): the browser offers the passkeys of this address in the field, and a pick signs in. */
  async #autofill() {
    // only where the page has a field that asks for it (the sign-in page writes autocomplete="username webauthn" only while the app has an address): elsewhere, such as the catalogue, nothing is asked of the door, so a page
    // never meets a 503 passkey.unavailable it did not ask for by a press
    if (!document.querySelector('input[autocomplete~="webauthn"]')) return;
    if (!window.PublicKeyCredential.isConditionalMediationAvailable || !await window.PublicKeyCredential.isConditionalMediationAvailable()) return;
    this.#conditional = new AbortController();
    const signal = this.#conditional.signal;
    try {
      const options = await post(this.dataset.begin);
      const got = await navigator.credentials.get({ publicKey: requestOptions(options), mediation: 'conditional', signal });
      this.#busy = true;
      await this.#finish(got);
    } catch (error) {
      // aborted by the button, or nothing picked: quiet; a refusal of the server is said
      if (error instanceof Refused) this.#say(this.#wordFor(error));
    } finally { this.#busy = false; }
  }
}

customElements.define('b-passkey', BPasskey);
