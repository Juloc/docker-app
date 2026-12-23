// <b-terminal>: a live terminal (CODE-06, decision 841). The server wrote the frame (TerminalScreen: title bar, screen, key bar) inside the hidden element, with the four addresses and every word as data- attributes
// (I18N-01); without this script the page shows its first state (WorkspaceStart, PAGE-01). The app's server keeps the exec and every permission check; this file only renders and talks to the addresses it was given.
//   open    POST data-open {name} -> {id, container, resumed}: a session of this person (taken up again when there is one); a refusal is {error: code}, the code looked up in data-e-<code> (the app's own texts)
//   output  GET  data-api + id + /output?from=N&format=raw -> {data (base64), next, lost, ended, reason}; the live stream data-live + id: event "out" ("offset:base64") and "end" (reason), one connection per address (stream.js)
//   keys    POST data-api + id + /input {data} (in order, one at a time, at most 4000 characters)   size: POST .../size {rows, cols}   end: POST .../close
// All three addresses must be paths of this server (a "/" and not "//" or "/\"); the id must be letters, digits, "_" and "-" (1 to 64) and goes through encodeURIComponent. Requests carry X-Base: 1.
// Output is hostile: it is only ever set as text (textContent); it can set no title, open no link and write no clipboard. Nothing typed or shown is logged or stored. Leaving the page does not close the session (the
// server resumes it); the stream, the timers and the observers stop with the element.
import { h, word } from './dom.js';
import { subscribe } from './stream.js';
import { Screen, Pump, InputQueue, Offsets, LIMITS, applyModifiers, rowString, takeTyped, decodeBase64, keyText, planPaste, safeAddress, safeCode, safeId } from './terminal-screen.js';

const KEYS = { Escape: '\x1b', Tab: '\t' };
const ARROWS = { ArrowUp: 'A', ArrowDown: 'B', ArrowRight: 'C', ArrowLeft: 'D' };
const POLL_MS = 20000;
const NOTE_MS = 4000;

class BTerminal extends HTMLElement {
  #frame = null; #view = null; #pre = null; #stateEl = null; #bar = null; #keysBar = null; #input = null; #probe = null;
  #back = null; #before = null; #cursor = null; #after = null; #ask = null; #backLast = '';
  #screen = null; #pump = null; #queue = null;
  #id = ''; #offsets = new Offsets(); #offs = []; #catching = null; #again = false; #resync = false; #replaying = false; #done = true;
  #abort = null; #observer = null; #frameId = 0; #paintTimer = 0; #sizeTimer = 0; #pollTimer = 0; #noteTimer = 0; #firstTimer = 0;
  #cell = { w: 8, h: 17 }; #pad = { x: 0, y: 0 }; #size = ''; #ctrl = false; #alt = false; #baseText = ''; #built = false; #gen = 0;

  connectedCallback() {
    const ok = safeAddress(this.dataset.open, location.origin) && safeAddress(this.dataset.api, location.origin) && safeAddress(this.dataset.live, location.origin)
      && this.dataset.api.endsWith('/') && this.dataset.live.endsWith('/') && this.dataset.name;
    this.#frame = this.querySelector('.term');
    this.#view = this.querySelector('.term-screen');
    if (!ok || !this.#frame || !this.#view) return;                   // no valid address: the first state stays and nothing is asked
    this.hidden = false;
    document.querySelector('section.workspace[data-workspace="terminal"]')?.setAttribute('hidden', '');
    if (!this.#built) this.#build();
    this.#observer = new ResizeObserver(() => this.#fit());
    this.#observer.observe(this.#view);
    this.#fit();
    this.#connect();
  }

  // Everything stops with the element: the stream, the timers, the observer, the requests. The session itself stays open on the server.
  disconnectedCallback() {
    this.#gen++;
    this.#unsubscribe();
    this.#observer?.disconnect(); this.#observer = null;
    this.#abort?.abort(); this.#abort = null;
    cancelAnimationFrame(this.#frameId); this.#frameId = 0;
    clearTimeout(this.#paintTimer); clearTimeout(this.#sizeTimer); clearTimeout(this.#noteTimer);
    this.#paintTimer = 0; this.#sizeTimer = 0; this.#noteTimer = 0;
    this.#closeAsk();
    this.#pump?.clear();
    this.#queue?.stop();
    this.#done = true;
  }

  #el(tag, cls, text) { return h(tag, { class: cls, text }); }

  #build() {
    this.#built = true;
    this.#stateEl = this.querySelector('.term-state');
    this.#bar = this.querySelector('.term-bar');
    this.#keysBar = this.querySelector('.term-keys');
    this.#baseText = this.#stateEl?.lastChild?.nodeValue ?? '';
    this.#back = document.createTextNode(''); this.#before = document.createTextNode('');
    this.#cursor = this.#view.querySelector('.term-cursor') ?? h('span', { class: 'term-cursor', 'aria-hidden': 'true' });
    this.#after = document.createTextNode('');
    this.#probe = h('span', { class: 'term-probe', 'aria-hidden': 'true', text: Array(21).join('M') });
    this.#view.replaceChildren(this.#back, this.#before, this.#cursor, this.#after, this.#probe);
    this.#view.setAttribute('aria-label', word(this, 'wScreen'));
    this.#pre = this.#view;
    this.#view.tabIndex = -1;                      // the input is the one stop: Shift+Tab goes out backwards, a click still focuses the input
    this.#input = h('textarea', { class: 'term-input', autocapitalize: 'off', autocomplete: 'off', autocorrect: 'off', spellcheck: 'false', 'aria-label': word(this, 'wInput'), rows: '1' });
    this.#frame.append(this.#input);
    if (this.#bar) {
      this.#bar.append(this.#barButton('wClose', 'term-close', () => this.#end()), this.#barButton('wNew', 'term-new', () => this.#connect()));
      this.#bar.querySelector('.term-new').hidden = true;
    }
    this.#screen = new Screen(24, 80, (text) => this.#send(text, true));
    this.#pump = new Pump(this.#screen);
    this.#view.addEventListener('mousedown', () => queueMicrotask(() => { if (!getSelection()?.toString()) this.#focus(); }));
    this.#view.addEventListener('focus', () => this.#focus());
    this.#input.addEventListener('keydown', (e) => this.#keydown(e));
    this.#input.addEventListener('beforeinput', (e) => this.#beforeinput(e));
    this.#input.addEventListener('input', (e) => this.#typed(e));
    this.#input.addEventListener('compositionend', () => this.#composed());
    this.#input.addEventListener('paste', (e) => { e.preventDefault(); this.#paste(e.clipboardData?.getData('text') ?? ''); });
    this.#input.addEventListener('drop', (e) => e.preventDefault());
    this.#keysBar?.addEventListener('mousedown', (e) => e.preventDefault());           // the input keeps the focus
    this.#keysBar?.addEventListener('click', (e) => { const b = e.target.closest?.('button[data-key]'); if (b && this.#keysBar.contains(b)) this.#key(b.dataset.key, b); });
  }

  #barButton(wordName, cls, onPress) {
    const b = h('button', { class: 'btn sm screen ' + cls, type: 'button', text: word(this, wordName) });
    b.addEventListener('mousedown', (e) => e.preventDefault());
    b.addEventListener('click', onPress);
    return b;
  }

  #focus() { this.#input?.focus({ preventScroll: true }); }

  // ---- state and words

  #status(kind, text) {
    this.#frame.classList.remove('wait', 'ok', 'fail');
    this.#frame.classList.add(kind);
    this.#baseText = text;
    this.#setText(text);
  }

  #setText(text) {
    const node = this.#stateEl?.lastChild;
    if (node && node.nodeType === Node.TEXT_NODE) node.nodeValue = text; else this.#stateEl?.append(document.createTextNode(text));
  }

  /** A note over the state for a few seconds (input refused), then the state again. */
  #note(text) {
    this.#setText(text);
    clearTimeout(this.#noteTimer);
    this.#noteTimer = setTimeout(() => this.#setText(this.#baseText), NOTE_MS);
  }

  #retry(on) { const b = this.#bar?.querySelector('.term-new'); if (b) b.hidden = !on; const c = this.#bar?.querySelector('.term-close'); if (c) c.hidden = on; }

  // ---- the wire

  async #call(path, method, body) {
    const init = { method, credentials: 'same-origin', redirect: 'error', headers: { 'X-Base': '1', Accept: 'application/json' }, signal: this.#abort?.signal };
    if (body !== undefined) { init.headers['Content-Type'] = 'application/json'; init.body = JSON.stringify(body); }
    return fetch(path, init);
  }

  async #post(what, body) {
    if (!this.#id) return false;
    try { return (await this.#call(this.dataset.api + encodeURIComponent(this.#id) + '/' + what, 'POST', body)).ok; } catch { return false; }
  }

  async #connect() {
    const gen = ++this.#gen;
    this.#unsubscribe();
    this.#abort?.abort();
    this.#abort = new AbortController();
    this.#done = false; this.#id = ''; this.#offsets = new Offsets(); this.#resync = false; this.#replaying = false; this.#catching = null; this.#again = false;
    this.#closeAsk();
    this.#pump.clear(); this.#queue?.stop();
    this.#queue = new InputQueue((piece) => this.#post('input', { data: piece }), { onLost: () => this.#lostInput() });
    this.#screen.clearAll(); this.#paint();
    this.#retry(false);
    this.#status('wait', word(this, 'wConnecting'));
    let res;
    try { res = await this.#call(this.dataset.open, 'POST', { name: this.dataset.name }); } catch { if (gen === this.#gen) this.#fail(word(this, 'wFailed')); return; }
    let body = null;
    try { body = await res.json(); } catch { /* no body */ }
    if (gen !== this.#gen) return;
    if (!res.ok || !safeId(body?.id)) {
      const code = safeCode(body?.error);
      const own = code ? this.getAttribute('data-e-' + code.replaceAll('_', '-')) : null;
      this.#fail(own || word(this, 'wFailed'));
      return;
    }
    this.#id = body.id;
    this.#replaying = body.resumed === true;          // only a session taken up again shows old output (whose questions were answered); a new one is answered from the start
    const live = this.dataset.live + encodeURIComponent(this.#id);
    this.#offs = [subscribe(live, 'out', (data) => this.#onOut(data)), subscribe(live, 'end', (reason) => this.#finished(String(reason).slice(0, 40)))];
    await this.#post('size', this.#sizeBody());
    await this.#catchUp(false);
    this.#replaying = false;
    if (gen !== this.#gen || this.#done) return;
    this.#status('ok', body.resumed ? word(this, 'wResumed') : word(this, 'wLive'));
    this.#focus();
    this.#firstTimer = setTimeout(() => this.#catchUp(false), 1500);        // the stream has no "opened" signal: one more look once it is likely open
    this.#pollTimer = setInterval(() => { if (!document.hidden && !this.#done) this.#catchUp(false); }, POLL_MS);
  }

  #unsubscribe() {
    for (const off of this.#offs) off();
    this.#offs = [];
    clearTimeout(this.#firstTimer); clearInterval(this.#pollTimer);
  }

  #fail(text) {
    this.#done = true;
    this.#closeAsk();
    this.#unsubscribe();
    this.#status('fail', text);
    this.#retry(true);
  }

  #finished(reason) {
    if (this.#done) return;
    this.#done = true;
    this.#closeAsk();
    this.#unsubscribe();
    this.#queue?.stop();
    const ended = reason === 'ended' || reason === 'closed';
    this.#status(ended ? 'wait' : 'fail', word(this, ended ? 'wEnded' : 'wLost'));
    this.#retry(true);
  }

  #lostInput() {
    if (this.#done) return;
    this.#done = true;
    this.#closeAsk();
    this.#unsubscribe();
    this.#status('fail', word(this, 'wInputLost'));
    this.#retry(true);
  }

  async #end() {
    if (!this.#id || this.#done) return;
    await this.#post('close');
    this.#finished('closed');
  }

  #onOut(data) {
    if (typeof data !== 'string' || this.#resync) return;
    const at = data.indexOf(':');
    if (at < 1 || at > 16) return;
    const offset = Number(data.slice(0, at));
    if (!Number.isSafeInteger(offset) || offset < 0) return;
    let bytes;
    try { bytes = decodeBase64(data.slice(at + 1)); } catch { return; }
    const taken = this.#offsets.feed(offset, bytes);
    if (taken.gap) this.#catchUp(false); else this.#show(taken.bytes, false);
  }

  /** Queues new bytes for the screen (mute: old output shown again); when too much waits it asks the server afresh instead of growing. */
  #show(bytes, mute) {
    if (!bytes || !bytes.length) return;
    if (!this.#pump.push(bytes, mute)) { this.#startOver(); return; }
    this.#schedule();
  }

  #startOver() {
    this.#resync = true;
    this.#pump.clear();
    this.#catchUp(true);
  }

  /** Asks for what came after the last offset seen (or, afresh, for everything the server still holds, of which only the tail is shown); one ask at a time. */
  #catchUp(fresh) {
    if (!this.#id) return Promise.resolve();
    if (this.#catching) { this.#again = true; return this.#catching; }
    const gen = this.#gen;
    const run = (async () => {
      do {
        const from = this.#resync ? 0 : this.#offsets.expected;
        this.#again = false;
        let body;
        try { const res = await this.#call(this.dataset.api + encodeURIComponent(this.#id) + '/output?format=raw&from=' + from, 'GET'); if (!res.ok) break; body = await res.json(); } catch { break; }
        if (gen !== this.#gen) return;
        let bytes = typeof body?.data === 'string' && body.data ? decodeBase64(body.data) : new Uint8Array(0);
        const next = Number.isSafeInteger(body?.next) && body.next >= 0 ? body.next : from + bytes.length;
        const lost = (from === 0 && this.#resync) || body.lost === true;
        if (lost && bytes.length > LIMITS.tailCap) bytes = bytes.subarray(bytes.length - LIMITS.tailCap);       // of a fresh start only the tail is shown
        const answer = this.#offsets.answer(next, bytes, lost);       // the bytes end at next, wherever the stream has got to meanwhile
        if (answer.reset) { this.#pump.clear(); this.#screen.clearAll(); this.#resync = false; }
        this.#show(answer.bytes, this.#replaying || lost);            // old output shown again: no answers to its questions
        if (body.ended) this.#finished(typeof body.reason === 'string' ? body.reason.slice(0, 40) : 'ended');
      } while (this.#again && !this.#done);
    })().catch(() => {});
    const mine = run.finally(() => { if (this.#catching === mine) this.#catching = null; });
    this.#catching = mine;
    void fresh;
    return mine;
  }

  // ---- keys: in order, capped, and stopped at the first failure

  #send(text, answer) {
    if (!this.#id || this.#done || !text) return;
    const result = this.#queue.add(text);
    if (result === 'full' && !answer) this.#note(word(this, 'wInputFull'));
  }

  #key(name, button) {
    if (this.#done) return;
    if (name === 'Control' || name === 'Alt') {
      if (name === 'Control') this.#ctrl = !this.#ctrl; else this.#alt = !this.#alt;
      button.setAttribute('aria-pressed', String(name === 'Control' ? this.#ctrl : this.#alt));
      return;
    }
    let text = null;
    if (ARROWS[name]) text = (this.#screen.appCursor ? '\x1bO' : '\x1b[') + ARROWS[name];
    else if (KEYS[name] !== undefined) text = KEYS[name];
    else if (name.length === 1 && name >= ' ' && name <= '~') text = name;
    if (text === null) return;
    this.#sendTyped(text, text.length > 1 || text < ' ');
    this.#focus();
  }

  /** Text from the keys or the key bar with the sticky Ctrl and Alt applied once (they let go after one key); whole: a named key, which only takes Alt as an ESC in front. */
  #sendTyped(text, whole) {
    let out = text;
    if (this.#ctrl || this.#alt) {
      out = whole ? (this.#alt && !text.startsWith('\x1b') ? '\x1b' + text : text) : applyModifiers(text, this.#ctrl, this.#alt);
      this.#ctrl = false; this.#alt = false;
      for (const b of this.#keysBar?.querySelectorAll('button[aria-pressed]') ?? []) b.setAttribute('aria-pressed', 'false');
      if (out === null) return;
    }
    this.#send(out, false);
  }

  #keydown(e) {
    const text = keyText(e, this.#screen.appCursor);
    if (text === null) return;
    e.preventDefault();
    this.#sendTyped(text, true);
  }

  #beforeinput(e) {
    if (e.inputType === 'deleteContentBackward' && !this.#input.value) { e.preventDefault(); this.#sendTyped('\x7f', true); }
    else if (e.inputType === 'insertLineBreak') { e.preventDefault(); this.#sendTyped('\r', true); }
  }

  // Text typed in the box is taken once and the box emptied; while a composition runs (a phone's keyboard composes ordinary words) the box is left alone, and the end of the composition takes it.
  #typed(e) {
    const { text, clear } = takeTyped(this.#input.value, e.isComposing);
    if (!clear) return;
    this.#input.value = '';
    if (e.inputType === 'insertFromPaste' || e.inputType === 'insertFromDrop' || e.inputType === 'insertFromYank') { this.#paste(text); return; }
    this.#sendTyped(text.replace(/\r\n|\n/g, '\r'), false);
  }

  #composed() {
    const { text, clear } = takeTyped(this.#input.value, false);
    if (!clear) return;
    this.#input.value = '';
    this.#sendTyped(text.replace(/\r\n|\n/g, '\r'), false);
  }

  // ---- paste: one place, with the plan of terminal-screen.js

  #paste(text) {
    const plan = planPaste(text, this.#screen.bracketed);
    if (plan.kind === 'none') return;
    if (plan.kind === 'refuse') { this.#note(word(this, 'wInputFull')); return; }
    if (plan.kind === 'send') { this.#send(plan.data, false); return; }
    this.#askPaste(plan);
  }

  #askPaste(plan) {
    this.#closeAsk();
    const done = (go) => { this.#closeAsk(); if (go) this.#send(plan.data, false); this.#focus(); };
    const cancel = h('button', { class: 'btn sm screen', type: 'button', text: word(this, 'wCancel') });
    const paste = h('button', { class: 'btn sm term-go', type: 'button', text: word(this, 'wPaste') });
    cancel.addEventListener('click', () => done(false));
    paste.addEventListener('click', () => done(true));
    const ask = h('div', { class: 'term-ask', role: 'alertdialog', 'aria-label': word(this, 'wPaste') },
      h('span', { class: 'term-ask-text', text: word(this, 'wPasteAsk').replace('{n}', String(plan.lines)) }), cancel, paste);
    ask.addEventListener('keydown', (e) => { if (e.key === 'Escape') { e.preventDefault(); done(false); } });
    this.#ask = ask;
    this.#view.after(ask);
    cancel.focus();
  }

  #closeAsk() { this.#ask?.remove(); this.#ask = null; }

  // ---- the screen: worked off in slices, one frame at a time

  #schedule() {
    if (this.#frameId || this.#paintTimer) return;
    if (document.hidden) this.#paintTimer = setTimeout(() => { this.#paintTimer = 0; this.#frameStep(); }, 100);
    else this.#frameId = requestAnimationFrame(() => { this.#frameId = 0; this.#frameStep(); });
  }

  #frameStep() {
    const more = this.#pump.run();
    this.#paint();
    if (more) this.#schedule();
  }

  #measure() {
    const box = this.#probe.getBoundingClientRect();
    if (box.width > 0 && box.height > 0) this.#cell = { w: box.width / 20, h: box.height };
    const style = getComputedStyle(this.#view);
    this.#pad = { x: (parseFloat(style.paddingLeft) || 0) + (parseFloat(style.paddingRight) || 0), y: (parseFloat(style.paddingTop) || 0) + (parseFloat(style.paddingBottom) || 0) };
  }

  #sizeBody() { return { rows: this.#screen.rows, cols: this.#screen.cols }; }

  #fit() {
    this.#measure();
    const cols = Math.floor((this.#view.clientWidth - this.#pad.x) / this.#cell.w);
    const rows = Math.floor((this.#view.clientHeight - this.#pad.y) / this.#cell.h);
    this.#screen.resize(rows, cols);
    this.#paint();
    const size = this.#screen.rows + 'x' + this.#screen.cols;
    if (size === this.#size) return;
    this.#size = size;
    clearTimeout(this.#sizeTimer);
    this.#sizeTimer = setTimeout(() => { if (this.#id && !this.#done) this.#post('size', this.#sizeBody()); }, 150);
  }

  #paint() {
    const view = this.#view; const s = this.#screen;
    const stuck = view.scrollTop + view.clientHeight >= view.scrollHeight - 4;
    const back = s.backText();
    if (back !== this.#backLast) { this.#back.nodeValue = back; this.#backLast = back; }
    const rows = [];
    for (let y = 0; y < s.rows; y++) rows.push(y === s.y ? '' : s.rowText(y));
    const line = s.grid[s.y];
    this.#before.nodeValue = rows.slice(0, s.y).map((r) => r + '\n').join('') + line.slice(0, s.x).join('');
    this.#cursor.textContent = line[s.x];
    this.#cursor.classList.toggle('off', !s.cursorOn);
    this.#after.nodeValue = rowString(line.slice(s.x + 1)) + '\n' + rows.slice(s.y + 1).join('\n');
    if (stuck) view.scrollTop = view.scrollHeight;
  }
}

customElements.define('b-terminal', BTerminal);
