// <b-pick>: the field "choose a file" of a form (FilePick.Field) and <b-pickdlg>: the one dialog behind its button (CODE-06: plain modules, no library). Without script the field is a plain <input type="file"> and
// this file does nothing. With script the button (a link of the dialog host, DialogHost.js, which fetches the card of the own server and shows it) opens the dialog, the person ticks files from the sources, and "Attach" hands them to the field: files of
// the device go into the real input (so the form posts them as it always does), a file of Files becomes a hidden input `{name}.pick` with its ticket, and each is a chip with a cross.
// The words come from data- attributes the server wrote (I18N-01); nothing here sends a byte of a file anywhere.
import { h, icon, word } from './dom.js';
import { pickValue, fits, acceptMessage } from './FilePickRules.js';

const sizeText = (el, n) => {
  const one = (key, v) => word(el, key).replace('{n}', v);
  if (n < 1024) return one('sizeB', String(n));
  if (n < 1048576) return one('sizeK', String(Math.round(n / 1024)));
  return one('sizeM', (n / 1048576).toFixed(1));
};

// the size on a chip, counted and named as the server writes it for a held file (Format.Bytes: thousands, B, kB, MB), so both read alike
const chipSize = (n) => {
  const tier = n < 1000 ? 0 : n < 999500 ? 1 : 2;
  const v = n / 1000 ** tier;
  const text = v.toLocaleString(document.documentElement.lang || undefined, { maximumFractionDigits: tier && v < 10 ? 1 : 0 });
  return `${text} ${['B', 'kB', 'MB'][tier]}`;
};

const keyOf = (e) => (e.kind === 'dev' ? `dev:${e.file.name}:${e.file.size}:${e.file.lastModified}` : `${e.kind}:${e.id}`);

class BPick extends HTMLElement {
  #input = null;
  #list = null;
  #entries = [];

  connectedCallback() {
    this.#input = this.querySelector('input[type="file"]');
    this.#list = this.querySelector('.pick-chips');
    if (!this.#input || !this.#list) return;
    // files the plain input already holds (the script came late) start the list
    this.#entries = [...this.#input.files].map((file) => ({ kind: 'dev', file }));
    this.#paint();
    // a choice made in the browser's own chooser (a button elsewhere that opens it) replaces the input's files: it joins what was chosen before
    this.#input.addEventListener('change', (event) => { if (event.isTrusted) this.attach([...this.#input.files].map((file) => ({ kind: 'dev', file }))); });
    // the cross of a held file takes the chip and its field; a change of the field tells the form that something is different
    this.#list.addEventListener('click', (event) => {
      const li = event.target instanceof Element && event.target.closest('.chip-x') ? event.target.closest('li.pick-held') : null;
      if (!li) return;
      li.remove();
      this.#list.hidden = !this.#list.children.length;
      this.#input.dispatchEvent(new Event('change', { bubbles: true }));
      this.querySelector('.pick-open')?.focus();
    });
  }

  get multiple() { return this.hasAttribute('data-multiple'); }

  /** What the dialog hands over: files of the device ({kind:'dev', file}) and picks ({kind:'files', id, name, size}). A field that takes one file keeps the last. */
  attach(items) {
    const kept = this.multiple ? this.#entries : [];
    const known = new Set(kept.map(keyOf));
    const fresh = items.filter((i) => !known.has(keyOf(i)));
    this.#entries = this.multiple ? [...kept, ...fresh] : fresh.slice(-1);
    this.#changed();
  }

  // the form's own script (an upload as soon as something is chosen) listens for "b-pick"
  #changed() {
    this.#sync();
    this.#paint();
    this.dispatchEvent(new CustomEvent('b-pick', { bubbles: true }));
  }

  #sync() {
    const transfer = new DataTransfer();
    for (const e of this.#entries) if (e.kind === 'dev') transfer.items.add(e.file);
    this.#input.files = transfer.files;
    for (const old of this.querySelectorAll('input.pick-hidden')) old.remove();
    for (const e of this.#entries) {
      const value = e.kind === 'dev' ? null : pickValue(e.kind, e.id);
      if (value) this.append(h('input', { type: 'hidden', class: 'pick-hidden', name: this.dataset.name + '.pick', value }));
    }
  }

  #paint() {
    const held = [...this.#list.querySelectorAll('li.pick-held')];
    this.#list.hidden = held.length + this.#entries.length === 0;
    this.#list.replaceChildren(...held, ...this.#entries.map((e, i) => {
      const name = e.kind === 'dev' ? e.file.name : e.name;
      const size = e.kind === 'dev' ? e.file.size : e.size;
      const label = word(this, 'remove').replace('{name}', name);
      const x = h('button', { class: 'chip-x', type: 'button', 'aria-label': label, title: label }, icon(this, 'x'));
      x.addEventListener('click', () => { this.#entries.splice(i, 1); this.#changed(); this.querySelector('.pick-open')?.focus(); });
      return h('li', { class: 'chip on list-bar-chip' }, h('span', { class: 'pick-name', text: name }), size > 0 ? h('span', { class: 'pick-size', text: chipSize(size) }) : null, x);
    }));
  }
}

// the dialog is the one of the dialog host (DialogHost.js, DIALOG-01): this closes the one an element of the card is in
const closeDialog = (el) => el.closest('dialog')?.close();

class BPickDlg extends HTMLElement {
  #field = null;
  #dev = [];          // {file, on}
  #go = null;
  #foot = null;
  #frames = [];        // the two frames of the Files page this dialog made: "Files" and "Google Drive"
  #origin = '';

  connectedCallback() {
    const dialog = this.closest('dialog');
    this.#field = document.getElementById(this.dataset.field || '');
    if (!dialog || !this.#field || typeof this.#field.attach !== 'function') return;
    this.#go = dialog.querySelector('[data-pick-go]');
    this.#foot = dialog.querySelector('.sheet-foot');
    this.#go?.addEventListener('click', () => this.#attach());
    for (const x of dialog.querySelectorAll('[data-pick-cancel]')) x.addEventListener('click', () => closeDialog(this));      // the cross of the head is closed by the dialog host
    for (const radio of this.querySelectorAll('input[name="pick-src"]')) radio.addEventListener('change', () => this.#show(radio.value));
    this.#devPane();
    this.#filesPane();
    this.#show(this.querySelector('input[name="pick-src"]:checked')?.value || 'dev');
  }

  disconnectedCallback() {
    window.removeEventListener('message', this.#onMessage);
  }

  get #accept() { return this.dataset.accept || ''; }
  get #multiple() { return this.hasAttribute('data-multiple'); }

  #show(src) {
    for (const pane of this.querySelectorAll('[data-pane]')) pane.hidden = pane.dataset.pane !== src;
    // the Files page has its own "Attach" and "Cancel" inside it: the foot of this dialog is not shown over a frame
    if (this.#foot) this.#foot.hidden = src !== 'dev';
    if (src !== 'dev') this.#openFrame(src);
    this.#count();
  }

  // ---- the Files app: its page in a frame (once for Files, once for Google Drive), and the messages it sends back (SEC-05: only from its origin AND from a frame this dialog made) ----
  #filesPane() {
    this.#frames = [...this.querySelectorAll('[data-pane] iframe')];
    if (!this.#frames.length) return;
    this.#origin = this.#frames[0].closest('[data-pane]').dataset.origin || '';
    window.addEventListener('message', this.#onMessage);
  }

  /** Gives a frame its address when its source is first chosen, and only an address on the origin the server named. */
  #openFrame(src) {
    const pane = this.querySelector(`[data-pane="${src}"]`);
    const frame = pane?.querySelector('iframe');
    if (!frame || frame.getAttribute('src')) return;
    try {
      const url = new URL(pane.dataset.src || '');
      if (url.origin === this.#origin && (url.protocol === 'https:' || url.protocol === 'http:')) frame.setAttribute('src', url.href);
    } catch { /* no address: the frame stays empty */ }
  }

  #onMessage = (event) => {
    const message = acceptMessage(event, this.#origin, ...this.#frames.map((f) => f.contentWindow));
    if (!message) return;
    // the files of the device that are ticked go along, so that nothing chosen in another source is lost (a field of one file keeps the last: the one of this message)
    if (message.type === 'pick') this.#field.attach([...this.#items(), ...message.files.map((f) => ({ kind: 'files', id: f.ticket, name: f.name, size: f.size }))]);
    if (message.type === 'pick' || message.type === 'cancel') closeDialog(this);
  };

  // ---- this device: a drop field, the chooser of the browser (on a phone: the camera, the photos or the files), and the files as rows with a check box ----
  #devPane() {
    const pane = this.querySelector('[data-pane="dev"]');
    const input = pane?.querySelector('input[type="file"]');
    if (!pane || !input) return;
    const drop = pane.querySelector('.pick-drop');
    pane.querySelector('.pick-choose')?.addEventListener('click', () => input.click());
    input.addEventListener('change', () => { this.#take([...input.files]); input.value = ''; });
    let depth = 0;
    drop.addEventListener('dragenter', (e) => { e.preventDefault(); depth++; drop.classList.add('over'); });
    drop.addEventListener('dragover', (e) => { e.preventDefault(); if (e.dataTransfer) e.dataTransfer.dropEffect = 'copy'; });
    drop.addEventListener('dragleave', () => { if (--depth <= 0) { depth = 0; drop.classList.remove('over'); } });
    drop.addEventListener('drop', (e) => { e.preventDefault(); depth = 0; drop.classList.remove('over'); if (e.dataTransfer?.files.length) this.#take([...e.dataTransfer.files]); });
  }

  #take(files) {
    const fine = files.filter((f) => fits(f, this.#accept));
    const note = this.querySelector('.pick-error');
    const first = files.find((f) => !fits(f, this.#accept));
    if (note) { note.hidden = !first; const span = note.querySelector('span'); if (span) span.textContent = first ? word(this, 'refused').replace('{name}', first.name) : ''; }
    if (!this.#multiple && fine.length) this.#dev = [];
    for (const file of this.#multiple ? fine : fine.slice(-1)) {
      if (!this.#dev.some((d) => d.file.name === file.name && d.file.size === file.size && d.file.lastModified === file.lastModified)) this.#dev.push({ file, on: true });
    }
    this.#paintDev();
    this.#count();
  }

  #row(name, meta, on, toggle) {
    const box = h('input', { class: 't-check', type: 'checkbox', 'aria-label': word(this, 'choose').replace('{name}', name) });
    box.checked = on;
    box.addEventListener('change', () => toggle(box.checked));
    return h('li', null, h('label', { class: 'row wrap' }, h('span', { class: 'dot' }, icon(this, 'file')), h('div', { class: 'g' }, h('span', { class: 'rn', text: name }), h('span', { class: 'rm', text: meta })), box));
  }

  #paintDev() {
    const list = this.querySelector('[data-pane="dev"] .pick-list');
    list.hidden = this.#dev.length === 0;
    list.replaceChildren(...this.#dev.map((d) => this.#row(d.file.name, sizeText(this, d.file.size), d.on, (on) => {
      if (on && !this.#multiple) for (const o of this.#dev) o.on = false;
      d.on = on;
      this.#paintDev();
      this.#count();
    })));
  }

  // ---- what is ticked, over every source ----
  #items() { return this.#dev.filter((d) => d.on).map((d) => ({ kind: 'dev', file: d.file })); }

  #count() {
    if (!this.#go) return;
    const n = this.#items().length;
    this.#go.disabled = n === 0;
    const label = this.#go.querySelector('.pick-go-n');
    if (label) label.textContent = n > 0 ? ` (${n})` : '';
  }

  #attach() {
    const items = this.#items();
    if (!items.length) return;
    this.#field.attach(items);
    closeDialog(this);
  }
}

// ---- "Save in Files": the dialog holds the Files app's save page; its message brings the slot, the own server puts the bytes there ----
const TOAST_MS = 8000;

/** The toast of the base (the .toast of Toast.cs): a line on a dark card with one link, in the region the page may already have. */
function toast(words, link) {
  let region = document.querySelector('.toasts');
  if (!region) { region = h('div', { class: 'toasts', 'aria-live': 'polite' }); document.body.append(region); }
  const t = h('div', { class: 'toast ok has-action', role: 'status' }, h('span', { class: 'toast-text', text: words.saved }),
    link ? h('a', { class: 'btn toast-action', href: link, text: words.open }) : null);
  region.append(t);
  const away = () => setTimeout(() => (t.matches(':hover, :focus-within') ? away() : t.remove()), TOAST_MS);   // it waits under the pointer and the focus
  away();
}

class BPickSave extends HTMLElement {
  #frame = null;
  #busy = false;

  connectedCallback() {
    const dialog = this.closest('dialog');
    this.#frame = this.querySelector('iframe');
    if (!dialog || !this.#frame) return;
    dialog.querySelector('.sheet-foot')?.setAttribute('hidden', '');      // the Files app has its own "Save here" and "Cancel"
    const url = this.#url();
    if (url) this.#frame.setAttribute('src', url);
    window.addEventListener('message', this.#onMessage);
  }

  disconnectedCallback() {
    window.removeEventListener('message', this.#onMessage);
  }

  #url() {
    try {
      const url = new URL(this.dataset.src || '');
      return url.origin === this.dataset.origin && (url.protocol === 'https:' || url.protocol === 'http:') ? url.href : '';
    } catch { return ''; }
  }

  #say(text) {
    const note = this.querySelector('.pick-error');
    if (!note) return;
    note.hidden = !text;
    const span = note.querySelector('span');
    if (span) span.textContent = text;
  }

  #onMessage = async (event) => {
    const message = acceptMessage(event, this.dataset.origin || '', this.#frame?.contentWindow);
    if (!message) return;
    // the Files page asks for the file's name (it is in no address): only its own frame hears it, and only on the Files origin
    if (message.type === 'ready') { this.#frame.contentWindow.postMessage({ type: 'base.files.name', v: 1, name: this.dataset.name || '' }, this.dataset.origin); return; }
    if (message.type === 'cancel') { closeDialog(this); return; }
    if (message.type !== 'save' || this.#busy) return;
    this.#busy = true;
    const words = { saved: word(this, 'saved'), open: word(this, 'open') };
    const origin = this.dataset.origin;
    try {
      const body = new URLSearchParams({ _token: this.dataset.token || '', ref: this.dataset.ref || '', slot: message.slot });
      const r = await fetch(this.dataset.post, { method: 'POST', credentials: 'same-origin', headers: { 'X-Base': '1', Accept: 'application/json' }, body });
      const answer = await r.json().catch(() => ({}));
      if (r.ok && answer.ok) {
        // the link only when it is an address on the origin of the Files app
        let link = '';
        try { const u = new URL(answer.link || ''); if (u.origin === origin) link = u.href; } catch { /* none */ }
        closeDialog(this);
        toast(words, link);
        return;
      }
      this.#say(answer.code === 'gone' ? word(this, 'gone') : answer.code === 'too_large' ? word(this, 'tooLarge') : word(this, 'failed'));
    } catch { this.#say(word(this, 'failed')); }
    this.#busy = false;
  };
}

customElements.define('b-pick', BPick);
customElements.define('b-picksave', BPickSave);
customElements.define('b-pickdlg', BPickDlg);
