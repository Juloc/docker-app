// <b-drop>: what the file drop does with script (CODE-06). The real <input type="file"> in the form already works; this adds dropping files on the field (it lights up while you drag over it), the list of the chosen
// files with their sizes and a button that removes one, and a refusal in words for a file that does not match accept. The chosen files stay in the real input (through a DataTransfer), so the form sends them as
// it always does: this script sends nothing and reads no file. The words come from data- attributes written by the server.
import { h, icon, word } from './dom.js';

class BDrop extends HTMLElement {
  #input = null;
  #list = null;
  #error = null;
  #send = null;
  #depth = 0;
  #multiple = false;
  #files = [];

  connectedCallback() {
    this.#input = this.querySelector('input[type="file"]');
    this.#list = this.querySelector('.drop-files');
    this.#error = this.querySelector('.drop-error');
    this.#send = this.querySelector('.drop-send');
    if (!this.#input || !this.#list) return;
    this.#multiple = this.hasAttribute('data-multiple');
    this.#input.addEventListener('change', () => this.#take([...this.#input.files], false));
    this.addEventListener('dragenter', (e) => { e.preventDefault(); this.#depth++; this.classList.add('over'); });
    this.addEventListener('dragover', (e) => { e.preventDefault(); if (e.dataTransfer) e.dataTransfer.dropEffect = 'copy'; });
    // dragenter and dragleave also fire for the children: count them, so the field does not flicker
    this.addEventListener('dragleave', () => { if (--this.#depth <= 0) { this.#depth = 0; this.classList.remove('over'); } });
    this.addEventListener('drop', (e) => {
      e.preventDefault();
      this.#depth = 0;
      this.classList.remove('over');
      // a dropped folder gives no paths: only the chooser takes a folder
      if (!this.hasAttribute('data-folder') && e.dataTransfer && e.dataTransfer.files.length) this.#take([...e.dataTransfer.files], true);
    });
    this.#files = [...this.#input.files];
    this.#paint();
  }

  #fits(file) {
    const accept = (this.dataset.accept || '').split(',').map((a) => a.trim().toLowerCase()).filter(Boolean);
    if (!accept.length) return true;
    const name = file.name.toLowerCase(), type = (file.type || '').toLowerCase();
    return accept.some((a) => (a.startsWith('.') ? name.endsWith(a) : a.endsWith('/*') ? type.startsWith(a.slice(0, -1)) : type === a));
  }

  // the chosen files of the chooser replace the list (the chooser shows what it holds); dropped files are added to a drop that takes several
  #take(files, dropped) {
    const refused = files.filter((f) => !this.#fits(f));
    this.#error.hidden = refused.length === 0;
    this.#error.textContent = refused.length ? word(this, 'refused').replace('{name}', refused[0].name) : '';
    const fitting = files.filter((f) => this.#fits(f));
    if (!fitting.length && dropped) return;
    this.#files = dropped && this.#multiple ? [...this.#files, ...fitting] : this.#multiple ? fitting : fitting.slice(0, 1);
    this.#store();
    this.#paint();
  }

  #store() {
    const transfer = new DataTransfer();
    for (const file of this.#files) transfer.items.add(file);
    this.#input.files = transfer.files;
  }

  #size(n) {
    const one = (key, v) => word(this, key).replace('{n}', v);
    if (n < 1024) return one('sizeB', String(n));
    if (n < 1048576) return one('sizeK', String(Math.round(n / 1024)));
    return one('sizeM', (n / 1048576).toFixed(1));
  }

  #paint() {
    this.classList.toggle('has-files', this.#files.length > 0);
    this.#list.hidden = this.#files.length === 0;
    if (this.#send) this.#send.disabled = this.#files.length === 0;
    this.#list.replaceChildren(...this.#files.map((file, i) => {
      const remove = h('button', { class: 'btn ghost icon-only', type: 'button', 'aria-label': word(this, 'remove').replace('{name}', file.name), title: word(this, 'remove').replace('{name}', file.name) }, icon(this, 'x'));
      remove.addEventListener('click', () => {
        this.#files.splice(i, 1);
        this.#store();
        this.#paint();
        this.querySelector('.drop-pick')?.focus?.();
      });
      return h('li', { class: 'drop-file' }, icon(this, 'file'), h('span', { class: 'drop-name', text: file.webkitRelativePath || file.name }), h('span', { class: 'drop-size', text: this.#size(file.size) }), remove);
    }));
  }
}

customElements.define('b-drop', BDrop);
