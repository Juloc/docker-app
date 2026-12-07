// <dk-terminal> (slice 9, decision 77, CODE-06): the screen of a container's terminal. A terminal is script by nature (PAGE-01, the workspace exception): without this file the page shows its first state, a notice and links. The element
// is written hidden and empty by the server, with the addresses and every word it shows as data- attributes (I18N-01); this file defines it. No library, no build step, nothing from another server.
//   open      POST data-open {name} -> {id, container, resumed}: a session of this person in this container (taken up again when there is one)
//   output    GET  data-api + id + /output?from=N&format=raw -> {data (base64), next, lost, ended, reason}   and the live stream data-live + id: event "out" (offset:base64) and "end" (reason)
//   keys      POST data-api + id + /input {data} (batched, in order)     size: POST .../size {rows, cols}     end: POST .../close
// Text is only ever set with textContent (SEC-05). The screen understands what a shell and its small programs use: printing with wrap, line feed and scroll (with a scrollback), carriage return, backspace, tab, the cursor moves, erasing, inserting
// and deleting lines and characters, a scroll region, the alternate screen, saving the cursor, the answer to a cursor position request. Colours and other looks are dropped.
(() => {
  const SCROLLBACK = 2000;
  const PAD = 8;

  class Screen {
    constructor(rows, cols, reply) {
      this.reply = reply;
      this.decoder = new TextDecoder('utf-8', { fatal: false });
      this.rows = rows; this.cols = cols;
      this.scrollback = [];
      this.reset();
    }

    blankRow() { return new Array(this.cols).fill(' '); }
    blank() { return Array.from({ length: this.rows }, () => this.blankRow()); }

    reset() {
      this.main = this.blank(); this.alt = null; this.grid = this.main;
      this.x = 0; this.y = 0; this.saved = [0, 0]; this.pending = false;
      this.top = 0; this.bottom = this.rows - 1;
      this.state = 0; this.buf = ''; this.cursorOn = true; this.appCursor = false; this.bracketed = false;
    }

    resize(rows, cols) {
      if (rows === this.rows && cols === this.cols) return;
      const fit = (grid) => {
        const out = grid.map((row) => row.length >= cols ? row.slice(0, cols) : row.concat(new Array(cols - row.length).fill(' ')));
        while (out.length > rows) { const gone = out.shift(); if (grid === this.main) this.pushScrollback(gone); this.y = Math.max(0, this.y - 1); }
        while (out.length < rows) out.push(new Array(cols).fill(' '));
        return out;
      };
      this.rows = rows; this.cols = cols;
      const onAlt = this.grid === this.alt;
      this.main = fit(this.main);
      if (this.alt) this.alt = fit(this.alt);
      this.grid = onAlt ? this.alt : this.main;
      this.top = 0; this.bottom = rows - 1;
      this.x = Math.min(this.x, cols - 1); this.y = Math.min(this.y, rows - 1);
    }

    pushScrollback(row) {
      this.scrollback.push(row.join('').replace(/ +$/, ''));
      if (this.scrollback.length > SCROLLBACK) this.scrollback.splice(0, this.scrollback.length - SCROLLBACK);
    }

    write(bytes) { for (const ch of this.decoder.decode(bytes, { stream: true })) this.feed(ch); }

    feed(ch) {
      const code = ch.charCodeAt(0);
      if (this.state === 0) {
        if (code === 0x1b) { this.state = 1; return; }
        if (code === 0x0a || code === 0x0b || code === 0x0c) { this.lineFeed(); return; }
        if (code === 0x0d) { this.x = 0; this.pending = false; return; }
        if (code === 0x08) { if (this.x > 0) this.x--; this.pending = false; return; }
        if (code === 0x09) { this.x = Math.min(this.cols - 1, (Math.floor(this.x / 8) + 1) * 8); return; }
        if (code < 0x20 || code === 0x7f) return;
        this.put(ch);
        return;
      }
      if (this.state === 1) {                                                // after ESC
        this.state = 0;
        if (ch === '[') { this.state = 2; this.buf = ''; }
        else if (ch === ']') { this.state = 3; this.buf = ''; }
        else if (ch === '(' || ch === ')' || ch === '*' || ch === '+' || ch === '#') this.state = 4;
        else if (ch === '7') this.saved = [this.x, this.y];
        else if (ch === '8') { [this.x, this.y] = this.saved; this.pending = false; }
        else if (ch === 'M') this.reverseIndex();
        else if (ch === 'D') this.lineFeed();
        else if (ch === 'E') { this.x = 0; this.lineFeed(); }
        else if (ch === 'c') this.reset();
        return;
      }
      if (this.state === 4) { this.state = 0; return; }                      // a character set: ignored
      if (this.state === 3) {                                                // OSC: until BEL or ESC \
        if (code === 0x07) this.state = 0;
        else if (code === 0x1b) this.state = 5;
        return;
      }
      if (this.state === 5) { this.state = 0; return; }
      // CSI: parameters and intermediates, then a final letter
      if (code >= 0x20 && code <= 0x3f) { if (this.buf.length < 64) this.buf += ch; return; }
      this.state = 0;
      if (code >= 0x40 && code <= 0x7e) this.csi(ch, this.buf);
    }

    put(ch) {
      if (this.pending) { this.x = 0; this.lineFeed(); this.pending = false; }
      this.grid[this.y][this.x] = ch;
      if (this.x >= this.cols - 1) this.pending = true; else this.x++;
    }

    lineFeed() {
      if (this.y === this.bottom) this.scrollUp(1);
      else if (this.y < this.rows - 1) this.y++;
    }

    reverseIndex() {
      if (this.y === this.top) this.scrollDown(1);
      else if (this.y > 0) this.y--;
    }

    scrollUp(n) {
      for (let i = 0; i < n; i++) {
        const gone = this.grid.splice(this.top, 1)[0];
        if (this.grid === this.main && this.top === 0) this.pushScrollback(gone);
        this.grid.splice(this.bottom, 0, this.blankRow());
      }
    }

    scrollDown(n) {
      for (let i = 0; i < n; i++) {
        this.grid.splice(this.bottom, 1);
        this.grid.splice(this.top, 0, this.blankRow());
      }
    }

    csi(final, raw) {
      const priv = raw.startsWith('?');
      const nums = raw.replace(/^[?>=!]/, '').split(';').map((s) => (s === '' ? NaN : parseInt(s, 10)));
      const n = (i, d) => (Number.isFinite(nums[i]) && nums[i] > 0 ? nums[i] : d);
      const clampX = (v) => Math.max(0, Math.min(this.cols - 1, v));
      const clampY = (v) => Math.max(0, Math.min(this.rows - 1, v));
      this.pending = false;
      switch (final) {
        case 'A': this.y = Math.max(this.top <= this.y ? this.top : 0, this.y - n(0, 1)); break;
        case 'B': this.y = Math.min(this.bottom >= this.y ? this.bottom : this.rows - 1, this.y + n(0, 1)); break;
        case 'C': this.x = clampX(this.x + n(0, 1)); break;
        case 'D': this.x = clampX(this.x - n(0, 1)); break;
        case 'E': this.x = 0; this.y = clampY(this.y + n(0, 1)); break;
        case 'F': this.x = 0; this.y = clampY(this.y - n(0, 1)); break;
        case 'G': case '`': this.x = clampX(n(0, 1) - 1); break;
        case 'd': this.y = clampY(n(0, 1) - 1); break;
        case 'H': case 'f': this.y = clampY(n(0, 1) - 1); this.x = clampX(n(1, 1) - 1); break;
        case 'J': this.eraseDisplay(Number.isFinite(nums[0]) ? nums[0] : 0); break;
        case 'K': this.eraseLine(Number.isFinite(nums[0]) ? nums[0] : 0); break;
        case 'L': if (this.y >= this.top && this.y <= this.bottom) for (let i = 0; i < n(0, 1); i++) { this.grid.splice(this.bottom, 1); this.grid.splice(this.y, 0, this.blankRow()); } break;
        case 'M': if (this.y >= this.top && this.y <= this.bottom) for (let i = 0; i < n(0, 1); i++) { this.grid.splice(this.y, 1); this.grid.splice(this.bottom, 0, this.blankRow()); } break;
        case 'P': { const row = this.grid[this.y]; row.splice(this.x, Math.min(n(0, 1), this.cols - this.x)); while (row.length < this.cols) row.push(' '); break; }
        case '@': { const row = this.grid[this.y]; for (let i = 0; i < n(0, 1); i++) row.splice(this.x, 0, ' '); row.length = this.cols; break; }
        case 'X': { const row = this.grid[this.y]; for (let i = 0; i < n(0, 1) && this.x + i < this.cols; i++) row[this.x + i] = ' '; break; }
        case 'S': this.scrollUp(n(0, 1)); break;
        case 'T': this.scrollDown(n(0, 1)); break;
        case 'r': { const t = n(0, 1) - 1, b = n(1, this.rows) - 1; if (t < b && b < this.rows) { this.top = t; this.bottom = b; } this.x = 0; this.y = 0; break; }
        case 's': this.saved = [this.x, this.y]; break;
        case 'u': [this.x, this.y] = this.saved; break;
        case 'n': if (!priv && nums[0] === 6) this.reply(`\x1b[${this.y + 1};${this.x + 1}R`); break;
        case 'c': if (!priv) this.reply('\x1b[?1;2c'); break;
        case 'h': case 'l': if (priv) for (const mode of nums) this.mode(mode, final === 'h'); break;
        default: break;                                                      // colours (m) and everything else: dropped
      }
    }

    mode(mode, on) {
      if (mode === 25) this.cursorOn = on;
      else if (mode === 1) this.appCursor = on;
      else if (mode === 2004) this.bracketed = on;
      else if (mode === 1049 || mode === 47 || mode === 1047) {
        if (on && this.grid === this.main) { this.saved = [this.x, this.y]; this.alt = this.blank(); this.grid = this.alt; this.top = 0; this.bottom = this.rows - 1; }
        else if (!on && this.grid === this.alt) { this.grid = this.main; this.alt = null; this.top = 0; this.bottom = this.rows - 1; [this.x, this.y] = this.saved; }
      }
    }

    eraseLine(mode) {
      const row = this.grid[this.y];
      const [from, to] = mode === 0 ? [this.x, this.cols] : mode === 1 ? [0, this.x + 1] : [0, this.cols];
      for (let i = from; i < to; i++) row[i] = ' ';
    }

    eraseDisplay(mode) {
      if (mode === 3) { this.scrollback = []; return; }
      if (mode === 2) { for (let y = 0; y < this.rows; y++) this.grid[y] = this.blankRow(); return; }
      this.eraseLine(mode);
      if (mode === 0) for (let y = this.y + 1; y < this.rows; y++) this.grid[y] = this.blankRow();
      else for (let y = 0; y < this.y; y++) this.grid[y] = this.blankRow();
    }

    /** The text of the scrollback and of the screen, and where the cursor is in it (the scrollback only counts on the main screen). */
    text() {
      const back = this.grid === this.main ? this.scrollback : [];
      const lines = back.concat(this.grid.map((row) => row.join('').replace(/ +$/, '')));
      return { text: lines.join('\n'), cursorRow: back.length + this.y };
    }
  }

  const KEYS = { Enter: '\r', Backspace: '\x7f', Tab: '\t', Escape: '\x1b', Delete: '\x1b[3~', PageUp: '\x1b[5~', PageDown: '\x1b[6~', Insert: '\x1b[2~' };

  class DkTerminal extends HTMLElement {
    #screen = null; #pre = null; #view = null; #cursor = null; #input = null; #state = null; #bar = null;
    #id = ''; #expected = 0; #source = null; #sending = Promise.resolve(); #pendingKeys = ''; #keyTimer = 0;
    #catching = null; #again = false; #frame = 0; #cell = { w: 8, h: 17 }; #size = ''; #sizeTimer = 0; #observer = null; #done = false; #probe = null;

    connectedCallback() {
      if (this.#view) return;
      this.hidden = false;
      document.querySelector('section.workspace[data-workspace="terminal"]')?.setAttribute('hidden', '');
      this.#build();
      this.#connect();
    }

    disconnectedCallback() {
      this.#close();
      this.#observer?.disconnect();
      cancelAnimationFrame(this.#frame);
      clearTimeout(this.#keyTimer);
      clearTimeout(this.#sizeTimer);
    }

    word(name) { return this.dataset['w' + name[0].toUpperCase() + name.slice(1).replace(/-([a-z])/g, (_, c) => c.toUpperCase())] || ''; }

    #el(tag, cls, text) {
      const el = document.createElement(tag);
      if (cls) el.className = cls;
      if (text !== undefined) el.textContent = text;
      return el;
    }

    #button(text, label, onPress) {
      const b = this.#el('button', 'btn sm quiet', text);
      b.type = 'button';
      if (label) b.title = label;
      b.addEventListener('mousedown', (e) => e.preventDefault());           // the screen keeps the focus
      b.addEventListener('click', onPress);
      return b;
    }

    #build() {
      this.#state = this.#el('span', 'dk-term-state');
      this.#state.setAttribute('role', 'status');
      this.#bar = this.#el('div', 'dk-term-bar');
      this.#bar.append(this.#state,
        this.#button(this.word('esc'), '', () => this.#keys('\x1b')),
        this.#button(this.word('tab'), '', () => this.#keys('\t')),
        this.#button(this.word('ctrlc'), '', () => this.#keys('\x03')),
        this.#button('↑', this.word('up'), () => this.#keys(this.#screen.appCursor ? '\x1bOA' : '\x1b[A')),
        this.#button('↓', this.word('down'), () => this.#keys(this.#screen.appCursor ? '\x1bOB' : '\x1b[B')),
        this.#button(this.word('close'), '', () => this.#end()));
      this.#pre = this.#el('pre', 'dk-term-pre');
      this.#cursor = this.#el('div', 'dk-term-cursor');
      this.#probe = this.#el('span', 'dk-term-probe', 'M'.repeat(20));
      this.#input = this.#el('textarea', 'dk-term-input');
      this.#input.setAttribute('aria-label', this.word('input'));
      this.#input.setAttribute('autocapitalize', 'off');
      this.#input.setAttribute('autocomplete', 'off');
      this.#input.setAttribute('autocorrect', 'off');
      this.#input.setAttribute('spellcheck', 'false');
      this.#view = this.#el('div', 'dk-term-screen');
      this.#view.setAttribute('role', 'log');
      this.#view.setAttribute('aria-label', this.word('screen'));
      this.#view.append(this.#pre, this.#cursor, this.#probe, this.#input);
      this.append(this.#bar, this.#view);
      this.#screen = new Screen(24, 80, (text) => this.#keys(text));
      this.#measure();
      this.#view.addEventListener('mousedown', () => queueMicrotask(() => { if (!getSelection()?.toString()) this.#input.focus(); }));
      this.#view.addEventListener('click', () => { if (!getSelection()?.toString()) this.#input.focus(); });
      this.#input.addEventListener('keydown', (e) => this.#keydown(e));
      this.#input.addEventListener('input', (e) => { if (!e.isComposing && this.#input.value) { this.#keys(this.#input.value); this.#input.value = ''; } });
      this.#input.addEventListener('compositionend', () => { if (this.#input.value) { this.#keys(this.#input.value); this.#input.value = ''; } });
      this.#input.addEventListener('paste', (e) => {
        const text = e.clipboardData?.getData('text');
        if (!text) return;
        e.preventDefault();
        this.#keys(this.#screen.bracketed ? '\x1b[200~' + text + '\x1b[201~' : text);
      });
      this.#observer = new ResizeObserver(() => this.#fit());
      this.#observer.observe(this.#view);
      this.#fit();
    }

    #measure() {
      const box = this.#probe.getBoundingClientRect();
      if (box.width > 0 && box.height > 0) this.#cell = { w: box.width / 20, h: box.height };
    }

    #fit() {
      this.#measure();
      const cols = Math.max(20, Math.floor((this.#view.clientWidth - 2 * PAD) / this.#cell.w));
      const rows = Math.max(5, Math.floor((this.#view.clientHeight - 2 * PAD) / this.#cell.h));
      this.#screen.resize(rows, cols);
      this.#paint();
      const size = rows + 'x' + cols;
      if (size === this.#size) return;
      this.#size = size;
      clearTimeout(this.#sizeTimer);
      this.#sizeTimer = setTimeout(() => { if (this.#id) this.#post('size', { rows, cols }); }, 150);
    }

    #status(text) { this.#state.textContent = text; }

    // ---- the wire

    async #api(path, method, body) {
      const init = { method, credentials: 'same-origin', headers: { 'X-Base': '1', Accept: 'application/json' } };
      if (body !== undefined) { init.headers['Content-Type'] = 'application/json'; init.body = JSON.stringify(body); }
      return fetch(path, init);
    }

    #post(what, body) { return this.#api(this.dataset.api + this.#id + '/' + what, 'POST', body).catch(() => null); }

    async #connect() {
      this.#done = false;
      this.#status(this.word('connecting'));
      let res;
      try { res = await this.#api(this.dataset.open, 'POST', { name: this.dataset.name }); } catch { this.#fail(this.word('failed')); return; }
      let body = null;
      try { body = await res.json(); } catch { /* no body */ }
      if (!res.ok || !body?.id) {
        const known = { terminal_protected: 'protected', terminal_not_running: 'notRunning', terminal_limit: 'limit', terminal_audit: 'audit' }[body?.error];
        this.#fail(known ? this.word(known === 'notRunning' ? 'not-running' : known) : this.word('failed'));
        return;
      }
      this.#id = body.id;
      this.#expected = 0;
      this.#screen.reset();
      this.#screen.resize(this.#screen.rows, this.#screen.cols);
      await this.#post('size', { rows: this.#screen.rows, cols: this.#screen.cols });
      await this.#catchUp();
      if (this.#done) return;
      this.#status(body.resumed ? this.word('resumed') : this.word('live'));
      this.#input.focus();
      const source = new EventSource(this.dataset.live + this.#id);
      this.#source = source;
      source.addEventListener('out', (e) => this.#onOut(e.data));
      source.addEventListener('end', (e) => this.#finished(e.data));
      source.onopen = () => { this.#catchUp(); };
    }

    #close() { this.#source?.close(); this.#source = null; }

    #fail(text) {
      this.#done = true;
      this.#status(text);
      this.#addRetry();
    }

    #addRetry() {
      if (this.#bar.querySelector('.dk-term-retry')) return;
      const retry = this.#button(this.word('new'), '', () => { retry.remove(); this.#connect(); });
      retry.classList.add('dk-term-retry');
      this.#bar.append(retry);
    }

    #finished(reason) {
      if (this.#done) return;
      this.#done = true;
      this.#close();
      this.#status(this.word(reason === 'ended' || reason === 'closed' ? 'ended' : 'lost'));
      this.#addRetry();
    }

    async #end() {
      if (!this.#id || this.#done) return;
      await this.#post('close');
      this.#finished('closed');
    }

    #onOut(data) {
      const at = data.indexOf(':');
      if (at < 1) return;
      this.#apply(Number(data.slice(0, at)), data.slice(at + 1));
    }

    /** Takes bytes that start at an offset: what was seen is skipped, a gap asks for what is missing. */
    #apply(offset, base64) {
      if (!Number.isFinite(offset)) return;
      let bytes;
      try { bytes = Uint8Array.from(atob(base64), (c) => c.charCodeAt(0)); } catch { return; }
      this.#take(offset, bytes);
    }

    #take(offset, bytes) {
      if (offset + bytes.length <= this.#expected) return;
      if (offset > this.#expected) { this.#catchUp(); return; }
      this.#screen.write(bytes.subarray(this.#expected - offset));
      this.#expected = offset + bytes.length;
      this.#schedule();
    }

    /** Asks for what came after the last offset seen; one ask at a time, and one more when something arrived meanwhile. */
    #catchUp() {
      if (this.#catching) { this.#again = true; return this.#catching; }
      this.#catching = (async () => {
        do {
          this.#again = false;
          let res;
          try { res = await this.#api(this.dataset.api + this.#id + '/output?format=raw&from=' + this.#expected, 'GET'); } catch { break; }
          if (!res.ok) break;
          const body = await res.json();
          const bytes = body.data ? Uint8Array.from(atob(body.data), (c) => c.charCodeAt(0)) : new Uint8Array(0);
          if (body.lost) { this.#screen.reset(); this.#expected = body.next - bytes.length; }       // the oldest part is gone: start the screen again from what is left
          this.#take(this.#expected, bytes);
          this.#expected = Math.max(this.#expected, body.next);
          if (body.ended) this.#finished(body.reason || 'ended');
        } while (this.#again);
      })().finally(() => { this.#catching = null; });
      return this.#catching;
    }

    // ---- keys, in order and batched

    #keys(text) {
      if (!this.#id || this.#done || !text) return;
      this.#pendingKeys += text;
      clearTimeout(this.#keyTimer);
      this.#keyTimer = setTimeout(() => this.#flushKeys(), 8);
    }

    #flushKeys() {
      const all = this.#pendingKeys;
      this.#pendingKeys = '';
      for (let i = 0; i < all.length; i += 4000) {
        const piece = all.slice(i, i + 4000);
        this.#sending = this.#sending.then(() => this.#post('input', { data: piece }));
      }
    }

    #keydown(e) {
      if (e.isComposing || e.metaKey) return;
      const app = this.#screen.appCursor;
      const arrows = { ArrowUp: 'A', ArrowDown: 'B', ArrowRight: 'C', ArrowLeft: 'D', Home: 'H', End: 'F' };
      let send = null;
      if (e.ctrlKey && !e.altKey && e.key.length === 1) {
        if (e.shiftKey && 'cCvV'.includes(e.key)) return;                       // Ctrl+Shift+C and V are the browser's copy and paste
        const c = e.key.toLowerCase().charCodeAt(0);
        if (c >= 97 && c <= 122) send = String.fromCharCode(c - 96);
        else if (e.key === '[') send = '\x1b';
        else if (e.key === '\\') send = '\x1c';
        else if (e.key === ']') send = '\x1d';
        else if (e.key === ' ' || e.key === '@') send = '\x00';
      } else if (arrows[e.key]) send = (app ? '\x1bO' : '\x1b[') + arrows[e.key];
      else if (KEYS[e.key] !== undefined) send = KEYS[e.key];
      else if (e.altKey && !e.ctrlKey && e.key.length === 1) send = '\x1b' + e.key;
      if (send === null) return;                                                // a printable key: the input event sends it
      e.preventDefault();
      this.#keys(send);
    }

    // ---- the screen

    #schedule() {
      if (this.#frame) return;
      this.#frame = requestAnimationFrame(() => { this.#frame = 0; this.#paint(); });
    }

    #paint() {
      const view = this.#view;
      const stuck = view.scrollTop + view.clientHeight >= view.scrollHeight - 4;
      const { text, cursorRow } = this.#screen.text();
      this.#pre.textContent = text;
      this.#cursor.hidden = !this.#screen.cursorOn;
      this.#cursor.style.left = PAD + this.#screen.x * this.#cell.w + 'px';
      this.#cursor.style.top = PAD + cursorRow * this.#cell.h + 'px';
      if (stuck) view.scrollTop = view.scrollHeight;
    }
  }

  if (!customElements.get('dk-terminal')) customElements.define('dk-terminal', DkTerminal);
})();
