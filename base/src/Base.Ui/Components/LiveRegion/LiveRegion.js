// <b-region>: a piece of a page that is asked for again when the live stream names it (CODE-06). The server wrote the piece as it is at load, so without script the page is that state. With script the element listens to the page's
// stream (stream.js: one connection per address, shared with a feed) for the event "region" whose data is this region's name, asks the part at data-src through the one fragment function (the marker header, this origin only) and puts in
// only what the server changed. Nothing is emptied while the answer is on its way; a failed ask changes nothing and is tried again at the next event. Events that come while an ask is on its way make ONE more ask after it.
//
// How it puts it in: the region keeps the server's last answer (at load: a copy of what the server wrote, taken before any other script of the page runs, so this module is linked first) and compares THAT with the new answer, not
// the page. So what a script or the person did on the page (a tick, a typed value, an open state, the menus Table.js copies into the rows) is no difference and stays. An element of the same tag and key (id, data-id, data-key, a
// row's check box or link) keeps its node; only the attributes and texts the server changed are written, and only where the page still has the old ones. Rows are matched by key, so a new one is inserted at its place and a gone one
// removed. A custom element this cannot look inside (all but a table, a menu, a context, a swap and a list of needs) is replaced only when the server's markup for it differs. Changed and new rows glow, never the whole list.
//
// While the person is busy in the region (a typed text field with the focus, an open menu, list, dialog or sheet, a drag) the update waits, and is asked for once when that ends.
//
// A region of readings (data-readings: numbers that change every few seconds) is different in three things only: nothing glows; while the page is hidden nothing is asked; and as soon as it is visible again it asks ONCE, whether or
// not an event came (the numbers are old, and the server may have stopped sending because nobody asked).
import { fragment, styled } from './dom.js';
import { subscribe } from './stream.js';

const LIMIT_MS = 20000;
const INSIDE = new Set(['b-table', 'b-menu', 'b-context', 'b-swap', 'b-needs']);
// a job key (JobKey.js, decision 995) takes over its own new state: it may have gone ahead of the region (a press), so attributes are not compared one by one; it keeps its node and its focus and nothing glows
const OWN = 'b-jobkey';
const ROW = 'tr, li, [data-id], [data-key]';
const FIELD = 'textarea, input:not([type=checkbox], [type=radio], [type=button], [type=submit], [type=hidden], [type=range], [type=color], [type=file])';
const OPEN = 'details[open] > .menu, dialog[open], .dialog[open], b-dropdown.open, b-date.open, :popover-open, b-sheet:target, .t-grip.drag, .dragging';
const ENDS = ['focusout', 'input', 'change', 'keyup', 'toggle', 'close', 'pointerup', 'dragend', 'drop'];

const opaque = (el) => el.localName === 'template' || (el.localName.includes('-') && !INSIDE.has(el.localName));
const parts = (node) => [...node.childNodes].filter((c) => c.nodeType === 1 || c.nodeType === 3);
const same = (a, b) => a.isEqualNode(b) && (a.localName !== 'template' || a.content.isEqualNode(b.content));

// what says that two elements are the same thing: the server's id or data key, else a row's own check box or link
function keyOf(el) {
  const own = el.id || el.getAttribute('data-id') || el.getAttribute('data-key') || el.getAttribute('name');
  if (own) return `${el.localName} ${el.getAttribute('type')} ${own} ${el.getAttribute('value') ?? ''}`;
  if (el.localName === 'tbody') { const head = el.querySelector('.t-gname'); return head ? 'tbody ' + head.textContent : null; }
  if (el.localName !== 'tr' && el.localName !== 'li') return null;
  const box = el.querySelector('input[type=checkbox][value]'), link = el.querySelector('a[href]');
  if (box) return `${el.localName} box ${box.name} ${box.value}`;
  return link ? `${el.localName} link ${link.getAttribute('href')}` : null;
}

// could b be a later state of a (or the node a script put in a's place)?
function alike(a, b) {
  if (a.nodeType !== b.nodeType) return false;
  if (a.nodeType === 3) return true;
  const key = keyOf(a);
  return a.localName === b.localName && key === keyOf(b) && (key !== null || a.getAttribute('class')?.split(' ')[0] === b.getAttribute('class')?.split(' ')[0]);
}

// which old child each new child was: by key, then the equal ones in their order, then the look-alikes in their order
function match(olds, nexts) {
  const from = new Map(), free = new Set(olds), keyed = new Map();
  const take = (next, old) => { from.set(next, old); free.delete(old); };
  for (const old of olds) {
    const key = old.nodeType === 1 ? keyOf(old) : null;
    if (key === null) continue;
    if (!keyed.has(key)) keyed.set(key, []);
    keyed.get(key).push(old);
  }
  for (const next of nexts) {
    const old = next.nodeType === 1 ? keyed.get(keyOf(next))?.shift() : null;
    if (old) take(next, old);
  }
  for (const fits of [(old, next) => old.isEqualNode(next), alike]) {
    for (const next of nexts) {
      if (from.has(next)) continue;
      for (const old of free) if (fits(old, next)) { take(next, old); break; }
    }
  }
  return from;
}

// a control whose value the person (or a script) changed since the server wrote it
function touched(el) {
  if (el.type === 'checkbox' || el.type === 'radio') return el.checked !== el.defaultChecked;
  if (el.localName !== 'select') return el.value !== el.defaultValue;
  const options = [...el.options], marked = options.filter((o) => o.defaultSelected);
  const first = !el.multiple && !marked.length ? options[0] : null;
  return options.some((o) => o.selected !== (o.defaultSelected || o === first));
}

const controls = (el) => [el, ...el.querySelectorAll('input, select, textarea')].filter((c) => c.matches('input, select, textarea') && touched(c));

// puts the values the person changed into the new markup of an element that had to be replaced
function keep(changed, into) {
  for (const was of changed) {
    const tick = was.type === 'checkbox' || was.type === 'radio';
    const now = [into, ...into.querySelectorAll('input, select, textarea')].find((c) => c.name === was.name && c.localName === was.localName && (!tick || c.value === was.value));
    if (!now) continue;
    if (tick) now.checked = was.checked;
    else if (was.localName === 'select') { const chosen = new Set([...was.selectedOptions].map((o) => o.value)); for (const o of now.options) o.selected = chosen.has(o.value); }
    else if (was.type !== 'file') now.value = was.value;
  }
}

class BRegion extends HTMLElement {
  #off = null;
  #run = null;
  #again = false;
  #server = null;                 // the last markup of the server, never in the page
  #nodes = new WeakMap();         // a node of #server -> its node in the page
  #glowing = new Set();
  #waiting = null;
  #dragging = false;

  connectedCallback() {
    const name = this.dataset.region;
    if (!name) return;
    if (!this.#server) {
      this.#server = document.implementation.createHTMLDocument('').importNode(this, true);
      this.#pair(this.#server, this);
      for (const node of this.#server.querySelectorAll('noscript')) node.remove();       // an answer has none (dom.js), so it is no difference; the page keeps its own
    }
    this.addEventListener('dragstart', this.#drag);
    this.addEventListener('dragend', this.#drag);
    if ('readings' in this.dataset) document.addEventListener('visibilitychange', this.#seen);
    const region = subscribe(this.dataset.stream, 'region', (data) => { if (String(data).trim() === name) this.refresh(); });
    // a piece still being worked on asks once when the stream is open: what happened between the page and the stream was told to nobody
    const opened = 'waiting' in this.dataset ? subscribe(this.dataset.stream, 'open', () => this.refresh()) : null;
    this.#off = () => { region(); opened?.(); };
  }

  disconnectedCallback() {
    this.removeEventListener('dragstart', this.#drag);
    this.removeEventListener('dragend', this.#drag);
    document.removeEventListener('visibilitychange', this.#seen);
    this.#dragging = false;
    this.#stopWaiting();
    if (this.#off) { this.#off(); this.#off = null; }
    if (this.#run) { this.#run.abort(); this.#run = null; }
  }

  /** Asks the part again now (an event does this; a page may too). While the person is busy in the region it waits. */
  async refresh() {
    if ('readings' in this.dataset && document.hidden) return;          // nobody looks: #seen asks when somebody does
    if (this.#run) { this.#again = true; return; }
    if (this.#busy()) { this.#wait(); return; }
    const control = new AbortController();
    this.#run = control;
    try {
      const address = new URL(this.dataset.src, location.href);
      if (address.origin !== location.origin) throw new Error('a part comes from this server only');
      const answer = await fetch(address, {
        credentials: 'same-origin',
        headers: { 'X-Base-Part': '1', Accept: 'text/html' },
        signal: AbortSignal.any([control.signal, AbortSignal.timeout(LIMIT_MS)]),
      });
      if (!answer.ok) throw new Error('status ' + answer.status);
      await styled(answer);
      const markup = await answer.text();
      if (this.#run !== control) return;
      if (this.#busy()) this.#wait();
      else this.#put(fragment(markup));
    } catch (error) {
      /* the piece stays as it is; the next event asks again */
    } finally {
      if (this.#run === control) {
        this.#run = null;
        if (this.#again && this.isConnected) { this.#again = false; this.refresh(); }
      }
    }
  }

  #seen = () => { if (!document.hidden) this.refresh(); };

  // ---- waiting while the person is busy

  #drag = (e) => { this.#dragging = e.type === 'dragstart'; };

  #busy() {
    const field = document.activeElement;
    if (field && this.contains(field) && (field.isContentEditable || (field.matches(FIELD) && field.value !== field.defaultValue))) return true;
    // the menus of a table's selection and columns hang at the page's end
    if (this.querySelector('b-table') && document.querySelector('.t-bulk-menu details[open], .t-cols-menu details[open]')) return true;
    return this.#dragging || this.querySelector(OPEN) !== null;
  }

  // no clock asks: every end of a busy state is an event or a change of the region, and each is looked at once
  #wait() {
    if (this.#waiting) return;
    const control = new AbortController();
    let queued = false;
    const look = () => {
      if (queued) return;
      queued = true;
      setTimeout(() => {
        queued = false;
        if (control.signal.aborted || this.#busy()) return;
        this.#stopWaiting();
        this.refresh();
      }, 0);
    };
    for (const type of ENDS) document.addEventListener(type, look, { capture: true, signal: control.signal });
    const watch = new MutationObserver(look);
    watch.observe(this, { subtree: true, childList: true, attributes: true, attributeFilter: ['class', 'open', 'aria-modal'] });      // aria-modal: a sheet closed (BottomSheet.js)
    control.signal.addEventListener('abort', () => watch.disconnect());
    this.#waiting = control;
  }

  #stopWaiting() { this.#waiting?.abort(); this.#waiting = null; }

  // ---- putting the answer in

  #put(next) {
    const focused = this.contains(document.activeElement) ? document.activeElement : null;
    this.#merge(this.#server, next, this);
    this.#server = next;
    if (focused && focused !== document.activeElement && focused.isConnected) focused.focus({ preventScroll: true });    // a moved row loses it
    if (!('readings' in this.dataset)) for (const el of this.#glowing) this.#glow(el);
    this.#glowing.clear();
    for (const table of this.querySelectorAll('b-table')) table.dispatchEvent(new Event('b-updated'));
  }

  // notes which node of the page a node of the server's markup is; the two have the same shape here
  #pair(server, page) {
    this.#nodes.set(server, page);
    const a = server.childNodes, b = page.childNodes;
    for (let i = 0; i < a.length && i < b.length; i++) this.#pair(a[i], b[i]);
  }

  // the same for markup the server did not change: the page's nodes go over from the old answer to the new one
  #carry(old, next) {
    const page = this.#nodes.get(old);
    if (page) this.#nodes.set(next, page);
    for (let i = 0; i < old.childNodes.length; i++) this.#carry(old.childNodes[i], next.childNodes[i]);
  }

  #copy(next) {
    const node = document.importNode(next, true);
    this.#pair(next, node);
    return node;
  }

  #merge(old, next, page) {
    const olds = parts(old), nexts = parts(next), from = match(olds, nexts);
    const here = new Map(), known = new Set(), adopted = new Set();
    for (const o of olds) {
      const node = this.#nodes.get(o);
      if (node && this.contains(node)) { here.set(o, node); known.add(node); }
    }
    // a script (a swap, a live value) may have put another node where one of the server's was: that one stands for it
    const strays = parts(page).filter((n) => !known.has(n));
    const adopt = (model) => { const i = strays.findIndex((s) => alike(model, s)); return i < 0 ? null : strays.splice(i, 1)[0]; };
    for (const o of olds) {
      if (here.has(o)) continue;
      const node = adopt(o);
      if (node) { here.set(o, node); adopted.add(o); }
    }
    const kept = new Set(from.values());
    for (const o of olds) if (!kept.has(o)) here.get(o)?.remove();

    const result = [];
    for (const n of nexts) {
      const o = from.get(n);
      const node = o && here.get(o);
      if (node) { result.push({ node: this.#update(o, n, node, adopted.has(o)) }); continue; }
      if (o && same(o, n)) continue;            // a script took it away and the server says nothing new
      const there = strays.findIndex((s) => s.isEqualNode(n));
      if (there >= 0) { const [found] = strays.splice(there, 1); this.#pair(n, found); result.push({ node: found }); continue; }
      result.push({ node: this.#copy(n), fresh: true });
    }

    let last = null;
    for (const { node, fresh } of result) {
      if (fresh) {
        if (last) last.after(node);
        else page.insertBefore(node, result.find((r) => !r.fresh && r.node.parentNode === page)?.node ?? null);
        this.#glowing.add(node.nodeType === 1 ? node : page);
      } else {
        if (node.parentNode !== page) continue;          // a script put it into a wrapper of its own
        if (last && !(last.compareDocumentPosition(node) & Node.DOCUMENT_POSITION_FOLLOWING)) last.after(node);
      }
      last = node;
    }
  }

  // old and next are the server's, node is the page's; answers the node that stands there now
  #update(old, next, node, adopted) {
    if (next.nodeType === 3) {
      if (old.data !== next.data) { node.data = next.data; this.#glowing.add(node.parentElement); }
      this.#nodes.set(next, node);
      return node;
    }
    if (next.localName === OWN && typeof node.take === 'function') {
      if (!same(old, next)) node.take(next);
      this.#nodes.set(next, node);
      return node;
    }
    if (adopted && node.isEqualNode(next)) { this.#pair(next, node); return node; }
    if (adopted || opaque(next)) {
      if (!adopted && same(old, next)) { this.#carry(old, next); return node; }
      const copy = this.#copy(next);
      keep(controls(node), copy);
      const focus = node.contains(document.activeElement) ? document.activeElement.id : '';
      node.replaceWith(copy);
      if (focus) document.getElementById(focus)?.focus({ preventScroll: true });
      this.#glowing.add(copy);
      return copy;
    }
    this.#nodes.set(next, node);
    const chosen = next.localName === 'select' && touched(node) ? new Set([...node.selectedOptions].map((o) => o.value)) : null;
    this.#attributes(old, next, node);
    this.#merge(old, next, node);
    if (chosen) for (const option of node.options) option.selected = chosen.has(option.value);
    return node;
  }

  // only what the server changed, and only where the page still has what the server wrote before; classes one by one, so those of scripts stay
  #attributes(old, next, node) {
    for (const name of new Set([...old.getAttributeNames(), ...next.getAttributeNames()])) {
      const was = old.getAttribute(name), is = next.getAttribute(name);
      if (was === is) continue;
      if (name === 'class') {
        const before = new Set(old.classList), after = new Set(next.classList);
        for (const c of before) if (!after.has(c)) node.classList.remove(c);
        for (const c of after) if (!before.has(c)) node.classList.add(c);
        this.#glowing.add(node);
      } else if (node.getAttribute(name) === was) {
        if (is === null) node.removeAttribute(name); else node.setAttribute(name, is);
      }
    }
    // the notice "the list changed" is shown by a script; a new mark of the server's list decides again
    if (old.getAttribute('data-rows') !== next.getAttribute('data-rows')) node.hidden = next.hasAttribute('hidden');
  }

  // the row that changed; outside a list the piece that changed; never a whole table or list for one of its parts
  #glow(el) {
    if (!el || el === this || !this.contains(el)) return;
    let row = el.closest(ROW);
    while (row && row.localName.includes('-')) row = row.parentElement.closest(ROW);
    if (row && row !== this && this.contains(row)) el = row;
    else {
      let top = el;
      while (top.parentElement !== this) top = top.parentElement;
      if (!top.matches('table, ul, ol, form') && !top.querySelector('table, ul, ol, form')) el = top;
    }
    el.classList.add('flash');
    el.addEventListener('animationend', () => el.classList.remove('flash'), { once: true });
  }
}

customElements.define('b-region', BRegion);
