// <b-needs>: the list of what needs the person (NeedsList.cs). The server wrote it and everything works without this script. It does two things only. It gives the words of all keys of a list one column, as wide as the longest of them (not in the two columns, where a key has its word in its middle).
// And when the list changes (a post swaps the part, a LiveRegion writes it again, in place or as a new element) a row that left fades, the others glide to their places and a new one comes in; nothing moves for a person who asked for no motion.
// It remembers where the rows stood, measured from its own corner, so the scroll place does not count; an element that replaces another of the same id takes that over.
import { SLIDE, still } from './glide.js';

const FADE_MS = 150;
const left = new Map();        // a list's id -> where its rows stood, for the element that takes its place

// a copy to fade out: what a row looks like, without ids, names or elements of a script
function plain(node) {
  if (node.nodeType !== 1 || node.namespaceURI !== 'http://www.w3.org/1999/xhtml') return node.cloneNode(true);
  const copy = document.createElement(node.localName === 'b-jobkey' ? 'div' : node.localName.includes('-') ? 'span' : node.localName);
  for (const { name, value } of node.attributes) if (name !== 'id' && name !== 'name') copy.setAttribute(name, value);
  copy.append(...[...node.childNodes].map(plain));
  return copy;
}

class BNeeds extends HTMLElement {
  #was = null;
  #events = [];

  connectedCallback() {
    this.#words();
    const before = left.get(this.id);
    left.delete(this.id);
    this.#note();
    if (before) this.#move(before);
    const changes = new MutationObserver(() => {
      this.#words();
      const was = this.#was;
      if (this.#signature() !== was?.signature) { this.#note(); this.#move(was); }
    });
    changes.observe(this, { childList: true, subtree: true, characterData: true });
    const size = new ResizeObserver(() => this.#note());
    size.observe(this);
    this.#events = [changes, size];
    document.fonts?.ready.then(() => { if (this.isConnected) { this.#words(); this.#note(); } });
  }

  disconnectedCallback() {
    for (const watch of this.#events) watch.disconnect();
    this.#events = [];
    if (this.id && this.#was) left.set(this.id, this.#was);
  }

  #rows() { return [...this.querySelectorAll('li[id]')]; }

  // which rows there are and in which column: only this moves something
  #signature() { return this.#rows().map((li) => (li.closest('section')?.classList[1] ?? '') + ' ' + li.id).join('|'); }

  // where something stands in the layout, from this element's corner: a running glide (a transform) does not count
  #place(el) {
    let x = 0, y = 0;
    for (let at = el; at && at !== this; at = at.offsetParent) { x += at.offsetLeft; y += at.offsetTop; }
    return { x, y };
  }

  // the height of what is written here, also while this element's own height still slides
  #height() { return Math.max(0, ...[...this.children].filter((c) => !c.classList.contains('nl-ghost')).map((c) => c.offsetTop + c.offsetHeight)); }

  #note() {
    if (!this.offsetWidth) return;
    const rows = new Map(this.#rows().map((li) => {
      const list = li.parentElement;
      return [li.id, { ...this.#place(li), width: li.offsetWidth, node: li, list: list.className, column: list.closest('section')?.className ?? '' }];
    }));
    this.#was = { rows, height: this.#height(), signature: this.#signature() };
  }

  #words() {
    if (this.classList.contains('nl-columns')) return;
    const range = document.createRange();
    let widest = 0;
    for (const key of this.querySelectorAll('.nl-keys .btn:not(.jk-key, .jk-link)')) {
      for (const text of key.childNodes) {
        if (text.nodeType !== 3) continue;
        range.selectNodeContents(text);
        widest = Math.max(widest, range.getBoundingClientRect().width);
      }
    }
    for (const word of this.querySelectorAll('.nl-keys .jk-l:not(.jk-running, .jk-reserve) > .jk-text')) widest = Math.max(widest, word.getBoundingClientRect().width);
    if (widest) this.style.setProperty('--nl-word', Math.ceil(widest) + 'px');
  }

  #move(before) {
    if (!before || still() || !this.offsetWidth) return;
    const rows = this.#rows(), here = new Set(rows.map((li) => li.id));
    const gone = [...before.rows].filter(([id]) => !here.has(id));
    for (const [, was] of gone) this.#fade(was);
    const time = { ...SLIDE, delay: gone.length ? FADE_MS : 0, fill: 'backwards' };
    for (const li of rows) {
      const was = before.rows.get(li.id);
      if (!was) { li.animate([{ opacity: 0, transform: 'translateY(10px)' }, { opacity: 1, transform: 'none' }], time); continue; }
      const at = this.#place(li), x = was.x - at.x, y = was.y - at.y;
      if (x || y) li.animate([{ transform: `translate(${x}px, ${y}px)` }, { transform: 'none' }], time);
    }
    // what follows the list slides along instead of jumping
    const height = this.#height();
    if (before.height !== height) this.animate([{ height: before.height + 'px' }, { height: height + 'px' }], time);
  }

  // the row that left, once more at its old place, until it has faded
  #fade(was) {
    const ghost = document.createElement('div'), list = document.createElement('ul');
    ghost.className = 'nl-ghost ' + was.column;
    ghost.inert = true;
    ghost.setAttribute('aria-hidden', 'true');
    list.className = was.list;
    list.append(plain(was.node));
    ghost.append(list);
    Object.assign(ghost.style, { left: was.x + 'px', top: was.y + 'px', width: was.width + 'px' });
    this.append(ghost);
    const gone = ghost.animate([{ opacity: 1 }, { opacity: 0 }], { duration: FADE_MS, fill: 'forwards' });
    gone.finished.catch(() => {}).then(() => ghost.remove());
  }
}

customElements.define('b-needs', BNeeds);
