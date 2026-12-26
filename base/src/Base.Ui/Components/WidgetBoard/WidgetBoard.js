// <b-widgetboard>: arranging the cards of a start page (decision 1066, CODE-06). Without this script every key of a card is a form and "back"/"forward" stand for the drag. With it a card is dragged (Drag.js: a mouse at once, a finger after a
// short hold, so the page still scrolls), the others make room at once, the page scrolls at its edges and letting go posts the order; a width jumps at once; the focused card moves with the arrows, + and - set its width and Delete removes it;
// each of these is said in the page's live region. Every press is one of the server's forms: b-swap around this element posts it and swaps the board, and while one is on its way the next waits here (none is lost).
import { dragGesture } from './Drag.js';
import { announce } from './dom.js';

const HOLD = 320;           // ms a finger holds a card before it lifts
const EDGE = 90;            // px from the top or bottom of the window where a drag scrolls the page
const STEP = 12;            // px a frame

class BWidgetBoard extends HTMLElement {
  #events = null;
  #flying = false;
  #queue = [];
  #drag = null;
  #added = null;

  connectedCallback() {
    this.#events = new AbortController();
    const on = { signal: this.#events.signal };
    this.addEventListener('submit', (e) => this.#submit(e), on);
    this.addEventListener('base-swapped', () => this.#swapped(), on);
    this.addEventListener('keydown', (e) => this.#key(e), on);
    this.addEventListener('pointerdown', (e) => this.#down(e), on);
    this.addEventListener('dragstart', (e) => e.preventDefault(), on);
    // there before any touch starts, so the browser waits for it: once a card is carried the finger's moves are ours, before that they scroll the page
    this.addEventListener('touchmove', (e) => { if (this.#drag?.gesture.started && e.cancelable) e.preventDefault(); }, { ...on, passive: false });
    // a phone that the person has not switched yet is arranged as a phone
    const root = this.querySelector('.wb-root');
    if (root?.hasAttribute('data-auto') && matchMedia('(max-width: 899px)').matches) {
      // only when b-swap around it can post: before that the form would load the page
      customElements.whenDefined('b-swap').then(() => { const phone = this.querySelector('form[data-form="device"] button[value="phone"]'); if (phone && this.isConnected) phone.form.requestSubmit(phone); });
    }
  }

  disconnectedCallback() {
    this.#drag?.gesture.cancel();
    this.#events?.abort();
  }

  #cards() { return [...this.querySelectorAll('.wb-card:not([hidden])')]; }
  #card(id) { return this.#cards().find((c) => c.dataset.id === id); }
  #form(kind, id) { return [...this.querySelectorAll(`form[data-form="${kind}"]`)].find((f) => id === undefined || f.dataset.id === id); }
  #say(key, values) { announce((this.dataset[key] || '').replace(/\{(\w+)\}/g, (m, k) => values[k] ?? m)); }

  // ---- posting: one press at a time (b-swap, outside this element, sends what is not stopped here) ----

  #submit(e) {
    const form = e.target;
    const kind = form.dataset.form;
    if (!kind) return;
    const press = { kind, id: form.dataset.id, value: e.submitter?.value, fields: Object.fromEntries([...form.querySelectorAll('input[type="hidden"]')].filter((i) => i.name === 'width' || i.name === 'ids').map((i) => [i.name, i.value])) };
    this.#show(form, kind);
    if (this.#flying) { e.preventDefault(); this.#queue.push(press); return; }
    this.#flying = true;
    if (kind === 'add') this.#added = { id: form.dataset.id, name: form.dataset.name };
  }

  // what the person sees at once, before the answer is here
  #show(form, kind) {
    const card = form.closest('.wb-card') ?? this.#card(form.dataset.id);
    if (!card) return;
    if (kind === 'width') {
      const input = form.querySelector('input[name="width"]');
      const width = +input.value;
      this.#widen(card, width);
      this.#say('sized', { name: card.dataset.name, w: width });
      // the next press asks for the next width, in the circle; after the post has read this one
      setTimeout(() => { input.value = String(width % this.#max() + 1); });
    } else if (kind === 'remove') {
      const cards = this.#cards(), at = cards.indexOf(card);
      const next = cards[at + 1] ?? cards[at - 1];
      this.#say('removed', { name: card.dataset.name });
      card.hidden = true;
      next?.focus({ preventScroll: true });
    }
  }

  #max() { return this.querySelector('.wb-root')?.dataset.device === 'phone' ? 2 : 4; }

  #widen(card, width) {
    for (let i = 1; i <= 4; i++) card.classList.remove(`wb-w${i}`);
    card.classList.remove('wb-n1', 'wb-n2');
    card.classList.add(`wb-w${width}`, width === 1 ? 'wb-n1' : 'wb-n2');
    card.dataset.width = String(width);
  }

  #swapped() {
    this.#flying = false;
    const added = this.#added;
    this.#added = null;
    if (added) {
      this.#say('added', added);
      // after the swap has put the scroll place back
      setTimeout(() => { const card = this.#card(added.id); card?.focus({ preventScroll: true }); card?.scrollIntoView({ block: 'center' }); }, 120);
    }
    // the next waiting press, once b-swap has let go of the last one
    if (this.#queue.length) setTimeout(() => this.#next());
  }

  #next() {
    const press = this.#queue.shift();
    if (!press || this.#flying) return;
    const form = this.#form(press.kind, press.kind === 'order' || press.kind === 'reset' || press.kind === 'device' ? undefined : press.id);
    if (!form) { this.#next(); return; }
    for (const [name, value] of Object.entries(press.fields)) { const input = form.querySelector(`input[name="${name}"]`); if (input) input.value = value; }
    const submitter = press.value === undefined ? undefined : form.querySelector(`button[value="${press.value}"]`) ?? undefined;
    form.requestSubmit(submitter);
  }

  #order() {
    const form = this.#form('order');
    if (!form) return;
    form.querySelector('input[name="ids"]').value = this.#cards().map((c) => c.dataset.id).join(' ');
    form.requestSubmit();
  }

  #place(card) {
    const cards = this.#cards();
    this.#say('moved', { name: card.dataset.name, n: cards.indexOf(card) + 1, m: cards.length });
  }

  // ---- the keyboard, on the focused card ----

  #key(e) {
    const card = e.target.closest?.('.wb-card');
    if (!card || card !== e.target || e.altKey || e.ctrlKey || e.metaKey) return;
    if (e.key === 'ArrowLeft' || e.key === 'ArrowUp' || e.key === 'ArrowRight' || e.key === 'ArrowDown') {
      e.preventDefault();
      const back = e.key === 'ArrowLeft' || e.key === 'ArrowUp';
      const cards = this.#cards(), other = cards[cards.indexOf(card) + (back ? -1 : 1)];
      if (!other) return;
      if (back) other.before(card); else other.after(card);
      card.focus();
      card.scrollIntoView({ block: 'nearest' });
      this.#place(card);
      this.#order();
    } else if (e.key === '+' || e.key === '=' || e.key === '-') {
      e.preventDefault();
      const width = +card.dataset.width + (e.key === '-' ? -1 : 1);
      if (width < 1 || width > this.#max()) return;
      const form = card.querySelector('form[data-form="width"]');
      form.querySelector('input[name="width"]').value = String(width);
      form.requestSubmit();
    } else if (e.key === 'Delete' || e.key === 'Backspace') {
      e.preventDefault();
      card.querySelector('form[data-form="remove"]')?.requestSubmit();
    }
  }

  // ---- the drag ----

  #down(e) {
    const card = e.target.closest?.('.wb-card');
    if (!card || this.#drag || e.button || e.target.closest('.wb-tools')) return;
    if (e.pointerType === 'mouse') { e.preventDefault(); card.focus({ preventScroll: true }); }
    const drag = { card, at: null, last: null, before: null, frame: 0 };
    const done = () => { cancelAnimationFrame(drag.frame); card.classList.remove('wb-lifted'); this.#drag = null; };
    this.#drag = drag;
    drag.gesture = dragGesture(e, {
      hold: HOLD,
      onStart: (p) => {
        drag.at = p;
        drag.before = this.#cards();
        card.classList.add('wb-lifted');
        const scroll = () => {
          if (this.#drag !== drag) return;
          const by = drag.at.y < EDGE ? -STEP : drag.at.y > innerHeight - EDGE ? STEP : 0;
          if (by) { scrollBy(0, by); this.#over(drag); }
          drag.frame = requestAnimationFrame(scroll);
        };
        drag.frame = requestAnimationFrame(scroll);
      },
      onMove: (p) => { drag.at = p; this.#over(drag); },
      onEnd: (p, cancelled) => {
        done();
        const before = drag.before;
        if (!card.isConnected) return;      // an earlier press swapped the board away under the drag
        if (!cancelled) { drag.at = p; this.#over(drag); }
        const now = this.#cards();
        if (cancelled) { const grid = card.parentElement; for (const c of before) grid.append(c); return; }
        if (now.some((c, i) => c !== before[i])) { this.#place(card); this.#order(); }
      },
      onAbort: () => done(),
    });
  }

  // the card under the pointer makes room: the held one goes before it, or after it when it came from in front
  #over(drag) {
    if (!drag.card.isConnected) return;
    const under = document.elementFromPoint(drag.at.x, drag.at.y)?.closest('.wb-card');
    if (!under || under === drag.card || !this.contains(under)) { drag.last = null; return; }
    if (under === drag.last) return;
    drag.last = under;
    const cards = this.#cards();
    if (cards.indexOf(drag.card) < cards.indexOf(under)) under.after(drag.card); else under.before(drag.card);
  }
}

customElements.define('b-widgetboard', BWidgetBoard);
