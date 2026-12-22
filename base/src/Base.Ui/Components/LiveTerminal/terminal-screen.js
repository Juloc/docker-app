// The parts of <b-terminal> that need no page (decision 841): the screen emulator, the sliced pump that feeds it, the input queue, the paste plan and the address checks. No DOM, no network and no timer
// of its own, so node runs it alone (LiveTerminalTests). Everything that arrives here is hostile: the program in the container writes what it likes. Text only ever leaves as a string of cells; nothing here
// sets a title, opens a link, writes the clipboard or answers with text it was given (SEC-05).
//
// The screen understands what a shell and its small programs use: printing with wrap, line feed and scroll (with a scrollback), carriage return, backspace, tab, the cursor moves, erasing, inserting and deleting
// lines and characters, a scroll region, the alternate screen, saving the cursor, and the answers to a cursor position request and a device attributes request. Colours and other looks are dropped. Every string
// control (OSC, DCS, SOS, PM, APC) is dropped without being stored, an unterminated one ends at a length cap. Every number of a control sequence is clamped before it is used, every repeat count to the screen's size.

export const LIMITS = Object.freeze({
  minRows: 5, maxRows: 300, minCols: 20, maxCols: 500,
  scrollback: 2000,
  maxParams: 16, maxParam: 65535,
  stringCap: 4096,                       // a string control that is not ended after this many characters is left (nothing of it is kept)
  replyBurst: 10, replyPerSecond: 10,    // the answers the screen makes by itself
  pendingCap: 8 * 1024 * 1024,           // bytes of output that wait to be shown; over it the element asks the server afresh
  tailCap: 2 * 1024 * 1024,              // of a fresh answer only the last part is shown
  sliceChunk: 256, sliceMs: 8,           // work per frame: the clock is looked at after every chunk of this many bytes
  inputCap: 65536, inputPiece: 4000,     // characters of input that wait, and the size of one post
});

const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));

/** The size of a screen: whole numbers, rows 5 to 300 and columns 20 to 500 (anything else, a NaN too, becomes the nearest or the least). */
export function clampSize(rows, cols) {
  const r = Number.isFinite(rows) ? Math.floor(rows) : LIMITS.minRows;
  const c = Number.isFinite(cols) ? Math.floor(cols) : LIMITS.minCols;
  return { rows: clamp(r, LIMITS.minRows, LIMITS.maxRows), cols: clamp(c, LIMITS.minCols, LIMITS.maxCols) };
}

/** An address of this server's own paths: starts with one "/", not "//" or "/\", no control character, space, backslash, "?" or "#". With a page origin it must also stay on it when resolved. */
export function safeAddress(value, origin) {
  if (typeof value !== 'string' || value.length < 1 || value.length > 512) return false;
  if (value[0] !== '/' || value[1] === '/' || value[1] === '\\') return false;
  for (let i = 0; i < value.length; i++) {
    const c = value.charCodeAt(i);
    if (c <= 0x20 || c === 0x7f || c === 0x5c || c === 0x3f || c === 0x23) return false;
  }
  if (origin) {
    try { if (new URL(value, origin).origin !== new URL(origin).origin) return false; } catch { return false; }
  }
  return true;
}

const ID = /^[A-Za-z0-9_-]{1,64}$/;
/** The id of a session as the server gives it: letters, digits, "_" and "-", 1 to 64 (the server's own ids are 32 hex digits). */
export const safeId = (id) => typeof id === 'string' && ID.test(id);

/** The error code the server answered, as a safe key to look up the app's own text (lower case, digits and "_"); '' for anything else. */
export const safeCode = (code) => (typeof code === 'string' && /^[a-z0-9_]{1,40}$/.test(code) ? code : '');

/**
 * What a paste becomes. The text loses every control character but tab and line feed (ESC, the other C0 controls such as Ctrl-C, Ctrl-D, Ctrl-O and DEL, and the C1 controls with 0x9b, the 8-bit CSI), so it cannot end a bracket early,
 * begin a sequence or act as a key; line breaks are one "\n" and go out as "\r", as Enter does (also inside the brackets, as xterm does). With bracketed paste on it goes between the two bracket sequences. With it off, a text with a line
 * break would run every line at once: the plan is to ask first, with the number of lines. A text over the cap is refused whole.
 * Returns { kind: 'send' | 'ask' | 'refuse' | 'none', data, lines }.
 */
export function planPaste(text, bracketed, cap = LIMITS.inputCap - 32) {
  if (typeof text !== 'string' || text === '') return { kind: 'none', data: '', lines: 0 };
  const clean = text.replace(/\r\n?/g, '\n').replace(/[\u0000-\u0008\u000b-\u001f\u007f-\u009f]/g, '');
  if (clean === '') return { kind: 'none', data: '', lines: 0 };
  if (clean.length > cap) return { kind: 'refuse', data: '', lines: 0 };
  const parts = clean.split('\n');
  if (parts[parts.length - 1] === '') parts.pop();
  const lines = parts.length;
  const keys = clean.replace(/\n/g, '\r');                         // a line break is Enter
  if (bracketed) return { kind: 'send', data: '\u001b[200~' + keys + '\u001b[201~', lines };
  return { kind: clean.includes('\n') ? 'ask' : 'send', data: keys, lines };
}

/** Base64 to bytes without a callback per byte (a burst is megabytes). Throws on bad base64, as atob does. */
export function decodeBase64(text) {
  const bin = atob(text);
  const out = new Uint8Array(bin.length);
  for (let i = 0; i < bin.length; i++) out[i] = bin.charCodeAt(i);
  return out;
}

const ARROWS = { ArrowUp: 'A', ArrowDown: 'B', ArrowRight: 'C', ArrowLeft: 'D', Home: 'H', End: 'F' };
const NAMED = { Enter: '\r', Backspace: '\x7f', Tab: '\t', Escape: '\x1b', Delete: '\x1b[3~', PageUp: '\x1b[5~', PageDown: '\x1b[6~', Insert: '\x1b[2~' };

/**
 * The bytes a key press stands for, or null when it is no key of the terminal (a printable key arrives as text with the input event; a browser shortcut stays the browser's). Shift+Tab is never taken: it is the way out of the
 * terminal for the keyboard. Ctrl+Shift+C and V are the browser's copy and paste.
 */
export function keyText(e, appCursor) {
  if (e.isComposing || e.metaKey) return null;
  if (e.key === 'Tab' && e.shiftKey && !e.ctrlKey && !e.altKey) return null;
  if (e.ctrlKey && !e.altKey && e.key.length === 1) {
    if (e.shiftKey && 'cCvV'.includes(e.key)) return null;
    return applyModifiers(e.key, true, false) ?? null;
  }
  if (ARROWS[e.key]) return (appCursor ? '\x1bO' : '\x1b[') + ARROWS[e.key];
  if (NAMED[e.key] !== undefined) return NAMED[e.key];
  if (e.altKey && !e.ctrlKey && e.key.length === 1) return '\x1b' + e.key;
  return null;
}

/** The text with the sticky modifiers of the key bar: Ctrl on one letter or one of [ \\ ] space @, Alt as an ESC in front. Anything else with Ctrl is not sent (null); more than one character is taken as typed text. */
export function applyModifiers(text, ctrl, alt) {
  let out = text;
  if (ctrl) {
    if (text.length !== 1) return null;
    const c = text.toLowerCase().charCodeAt(0);
    if (c >= 97 && c <= 122) out = String.fromCharCode(c - 96);
    else if (text === '[') out = '\x1b';
    else if (text === '\\') out = '\x1c';
    else if (text === ']') out = '\x1d';
    else if (text === ' ' || text === '@') out = '\x00';
    else return null;
  }
  return alt ? '\x1b' + out : out;
}

/** A row of cells as text without its trailing blanks, found by walking back from the end (a regex on a long inner run of blanks is quadratic). */
export function rowString(cells) {
  let end = cells.length;
  while (end > 0 && cells[end - 1] === ' ') end--;
  return end === 0 ? '' : (end === cells.length ? cells.join('') : cells.slice(0, end).join(''));
}

/**
 * Where the output stands: the offset of the next byte wanted, and what to take of a piece that starts at an offset. feed() is for the stream (a piece "offset:bytes"): what was seen is skipped (null), a gap
 * says to ask the server ({gap}), else the new part is returned. answer() is for the server's answer to a read: its bytes END at `next`, so they start at next - length, wherever the stream has got to meanwhile;
 * only the part past what is seen is returned. A `lost` answer (the oldest part is gone, or a fresh start) says {reset: true}: the screen starts again from these bytes.
 */
export class Offsets {
  constructor() { this.expected = 0; }

  feed(offset, bytes) {
    const end = offset + bytes.length;
    if (end <= this.expected) return { bytes: null };
    if (offset > this.expected) return { gap: true, bytes: null };
    const part = bytes.subarray(this.expected - offset);
    this.expected = end;
    return { bytes: part };
  }

  answer(next, bytes, lost) {
    const start = next - bytes.length;
    if (lost || start > this.expected) { this.expected = Math.max(next, 0); return { reset: true, bytes }; }
    if (next <= this.expected) return { bytes: null };
    const part = bytes.subarray(this.expected - start);
    this.expected = next;
    return { bytes: part };
  }
}

/** What to do with the text of the input box: while a composition runs it is left alone; after it (or for a plain key) it is taken once and cleared. */
export function takeTyped(value, composing) {
  if (composing || !value) return { text: '', clear: false };
  return { text: value, clear: true };
}

export class Screen {
  /**
   * @param rows, cols  the size (clamped)
   * @param reply       called with the text the screen answers by itself (only numbers it computed)
   * @param options     { now: () => ms for the rate limit, scrollback: lines kept }
   */
  constructor(rows, cols, reply = () => {}, options = {}) {
    this.reply = reply;
    this.now = options.now || (() => (typeof performance === 'object' ? performance.now() : Date.now()));
    this.scrollCap = options.scrollback ?? LIMITS.scrollback;
    this.decoder = new TextDecoder('utf-8', { fatal: false });
    const size = clampSize(rows, cols);
    this.rows = size.rows; this.cols = size.cols;
    this.template = new Array(this.cols).fill(' ');
    this.scrollback = [];
    this.backVersion = 0;
    this.muted = false;                  // true while old output is shown again (a catch-up): its questions were answered long ago
    this.tokens = LIMITS.replyBurst; this.tokenAt = this.now();
    this.reset();
  }

  blankRow() { return this.template.slice(); }
  blankRows(n) { return Array.from({ length: n }, () => this.template.slice()); }
  blank() { return Array.from({ length: this.rows }, () => this.blankRow()); }

  /** A full reset (RIS): the screen, the modes and the parser; the scrollback stays. */
  reset() {
    this.main = this.blank(); this.alt = null; this.grid = this.main;
    this.x = 0; this.y = 0; this.saved = [0, 0]; this.pending = false;
    this.top = 0; this.bottom = this.rows - 1;
    this.state = 0; this.cursorOn = true; this.appCursor = false; this.bracketed = false;
    this.clearSeq();
  }

  clearSeq() { this.params = []; this.cur = -1; this.priv = ''; this.inter = false; this.bad = false; this.strLen = 0; }

  /** Drops the scrollback too (a fresh start from the server). */
  clearAll() { this.scrollback = []; this.backVersion++; this.reset(); }

  resize(rows, cols) {
    const size = clampSize(rows, cols);
    if (size.rows === this.rows && size.cols === this.cols) return;
    const onAlt = this.grid === this.alt;
    const fit = (grid, isMain) => {
      const out = grid.map((row) => (row.length >= size.cols ? row.slice(0, size.cols) : row.concat(new Array(size.cols - row.length).fill(' '))));
      const excess = out.length - size.rows;
      if (excess > 0) {
        const fromTop = (isMain === onAlt) ? 0 : clamp(this.y - (size.rows - 1), 0, excess);   // only the grid the cursor is on shifts up
        for (let i = 0; i < fromTop; i++) { const gone = out.shift(); if (isMain) this.pushScrollback(gone); }
        out.length = size.rows;
        if (!(isMain === onAlt)) this.y -= fromTop;
      }
      while (out.length < size.rows) out.push(new Array(size.cols).fill(' '));
      return out;
    };
    this.cols = size.cols; this.rows = size.rows;
    this.template = new Array(this.cols).fill(' ');
    this.main = fit(this.main, true);
    if (this.alt) this.alt = fit(this.alt, false);
    this.grid = onAlt && this.alt ? this.alt : this.main;
    this.top = 0; this.bottom = this.rows - 1;
    this.x = Math.min(this.x, this.cols - 1); this.y = clamp(this.y, 0, this.rows - 1);
    this.saved = [Math.min(this.saved[0], this.cols - 1), Math.min(this.saved[1], this.rows - 1)];
    this.pending = false;
  }

  pushScrollback(row) {
    this.scrollback.push(rowString(row));
    if (this.scrollback.length > this.scrollCap) this.scrollback.shift();
    this.backVersion++;
  }

  /** Takes bytes (a piece of the stream, split anywhere). */
  write(bytes) {
    const text = this.decoder.decode(bytes, { stream: true });
    for (let i = 0; i < text.length; i++) {
      const code = text.codePointAt(i);
      if (code > 0xffff) { this.feed(code, String.fromCodePoint(code)); i++; } else this.feed(code, text[i]);
    }
  }

  feed(code, ch) {
    switch (this.state) {
      case 0: return this.ground(code, ch);
      case 1: return this.afterEsc(code, ch);
      case 2: return this.csiChar(code, ch);
      case 3:                                                        // a string control: dropped until BEL, ST (ESC \), CAN or SUB, or the cap
        if (code === 0x07 || code === 0x18 || code === 0x1a) this.state = 0;
        else if (code === 0x1b) this.state = 5;
        else if (++this.strLen > LIMITS.stringCap) this.state = 0;
        return undefined;
      case 4: this.state = 0; return undefined;                      // a character set and the like: one more character, ignored
      default:                                                       // 5: ESC inside a string control: "\" ends it, anything else begins a new escape
        this.state = 0;
        if (code !== 0x5c) { this.state = 1; this.afterEsc(code, ch); }
        return undefined;
    }
  }

  ground(code, ch) {
    if (code >= 0x20) {
      if (code === 0x7f || (code >= 0x80 && code <= 0x9f)) return;      // DEL and the C1 controls (also the 8-bit CSI and OSC) do nothing
      this.put(ch);
      return;
    }
    switch (code) {
      case 0x1b: this.state = 1; break;
      case 0x0a: case 0x0b: case 0x0c: this.lineFeed(); break;
      case 0x0d: this.x = 0; this.pending = false; break;
      case 0x08: if (this.x > 0) this.x--; this.pending = false; break;
      case 0x09: this.x = Math.min(this.cols - 1, (Math.floor(this.x / 8) + 1) * 8); break;
      default: break;
    }
  }

  afterEsc(code, ch) {
    this.state = 0;
    switch (ch) {
      case '[': this.state = 2; this.clearSeq(); break;
      case ']': case 'P': case 'X': case '^': case '_': this.state = 3; this.strLen = 0; break;
      case '(': case ')': case '*': case '+': case '#': case '%': case ' ': this.state = 4; break;
      case '7': this.saved = [this.x, this.y]; break;
      case '8': this.restore(); break;
      case 'M': this.reverseIndex(); break;
      case 'D': this.lineFeed(); break;
      case 'E': this.x = 0; this.lineFeed(); break;
      case 'c': this.reset(); break;
      case '\u001b': this.state = 1; break;
      default:
        if (code === 0x18 || code === 0x1a) break;
        if (code < 0x20) this.ground(code, ch);
        break;
    }
  }

  csiChar(code, ch) {
    if (code >= 0x30 && code <= 0x39) {
      if (this.inter) { this.bad = true; return; }
      this.cur = Math.min((this.cur < 0 ? 0 : this.cur) * 10 + (code - 0x30), LIMITS.maxParam);
    } else if (code === 0x3b || code === 0x3a) {
      if (this.params.length < LIMITS.maxParams) this.params.push(this.cur); else this.bad = true;
      this.cur = -1;
    } else if (code >= 0x3c && code <= 0x3f) {
      if (this.priv === '' && this.params.length === 0 && this.cur < 0 && !this.inter) this.priv = ch; else this.bad = true;
    } else if (code >= 0x20 && code <= 0x2f) {
      this.inter = true;
    } else if (code >= 0x40 && code <= 0x7e) {
      this.state = 0;
      if (this.params.length < LIMITS.maxParams) this.params.push(this.cur); else this.bad = true;
      if (!this.inter && !this.bad) this.csi(ch);
    } else if (code === 0x1b) {
      this.state = 1;
    } else if (code === 0x18 || code === 0x1a || code === 0x7f || code >= 0x80) {
      this.state = 0;
    } else {
      this.state = 0;                                                 // another control character ends the sequence and does its own work
      this.ground(code, ch);
    }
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

  restore() {
    this.x = clamp(this.saved[0], 0, this.cols - 1);
    this.y = clamp(this.saved[1], 0, this.rows - 1);
    this.pending = false;
  }

  // Blocks of rows move with one splice each (a count of 300 on a screen of 300 rows is one move, not 300).
  scrollUp(n) {
    const k = Math.min(n, this.bottom - this.top + 1);
    const gone = this.grid.splice(this.top, k);
    if (this.grid === this.main && this.top === 0) for (const row of gone) this.pushScrollback(row);
    this.grid.splice(this.bottom - k + 1, 0, ...this.blankRows(k));
  }

  scrollDown(n) {
    const k = Math.min(n, this.bottom - this.top + 1);
    this.grid.splice(this.bottom - k + 1, k);
    this.grid.splice(this.top, 0, ...this.blankRows(k));
  }

  insertLines(n) {
    const k = Math.min(n, this.bottom - this.y + 1);
    this.grid.splice(this.bottom - k + 1, k);
    this.grid.splice(this.y, 0, ...this.blankRows(k));
  }

  deleteLines(n) {
    const k = Math.min(n, this.bottom - this.y + 1);
    this.grid.splice(this.y, k);
    this.grid.splice(this.bottom - k + 1, 0, ...this.blankRows(k));
  }

  /** A number of the sequence: the parameter, or the default when it is missing or 0. */
  n(i, d) { const v = this.params[i]; return v !== undefined && v > 0 ? v : d; }

  /** Takes one answer's worth from the allowance (replyBurst, refilled replyPerSecond a second); false when it is spent. */
  allow() {
    if (this.muted) return false;
    const at = this.now();
    this.tokens = Math.min(LIMITS.replyBurst, this.tokens + Math.max(0, at - this.tokenAt) * LIMITS.replyPerSecond / 1000);
    this.tokenAt = at;
    if (this.tokens < 1) return false;
    this.tokens -= 1;
    return true;
  }

  csi(final) {
    const priv = this.priv !== '';
    const first = this.params[0];
    const clampX = (v) => clamp(v, 0, this.cols - 1);
    const clampY = (v) => clamp(v, 0, this.rows - 1);
    const rowsN = () => Math.min(this.n(0, 1), this.rows);            // a repeat count never goes over the screen
    const colsN = () => Math.min(this.n(0, 1), this.cols);
    this.pending = false;
    if (priv && final !== 'h' && final !== 'l') return;                // "?", ">", "=" and "!" only mean something for modes
    switch (final) {
      case 'A': this.y = Math.max(this.top <= this.y ? this.top : 0, this.y - this.n(0, 1)); break;
      case 'B': this.y = Math.min(this.bottom >= this.y ? this.bottom : this.rows - 1, this.y + this.n(0, 1)); break;
      case 'C': this.x = clampX(this.x + this.n(0, 1)); break;
      case 'D': this.x = clampX(this.x - this.n(0, 1)); break;
      case 'E': this.x = 0; this.y = clampY(this.y + this.n(0, 1)); break;
      case 'F': this.x = 0; this.y = clampY(this.y - this.n(0, 1)); break;
      case 'G': case '`': this.x = clampX(this.n(0, 1) - 1); break;
      case 'd': this.y = clampY(this.n(0, 1) - 1); break;
      case 'H': case 'f': this.y = clampY(this.n(0, 1) - 1); this.x = clampX(this.n(1, 1) - 1); break;
      case 'J': this.eraseDisplay(first > 0 ? first : 0); break;
      case 'K': this.eraseLine(first > 0 ? first : 0); break;
      case 'L': if (this.y >= this.top && this.y <= this.bottom) this.insertLines(rowsN()); break;
      case 'M': if (this.y >= this.top && this.y <= this.bottom) this.deleteLines(rowsN()); break;
      case 'P': { const row = this.grid[this.y]; row.splice(this.x, Math.min(colsN(), this.cols - this.x)); while (row.length < this.cols) row.push(' '); break; }
      case '@': { const row = this.grid[this.y]; row.splice(this.x, 0, ...new Array(colsN()).fill(' ')); row.length = this.cols; break; }
      case 'X': { const row = this.grid[this.y]; const end = Math.min(this.cols, this.x + colsN()); for (let i = this.x; i < end; i++) row[i] = ' '; break; }
      case 'S': this.scrollUp(rowsN()); break;
      case 'T': this.scrollDown(rowsN()); break;
      case 'r': { const t = this.n(0, 1) - 1, b = this.n(1, this.rows) - 1; if (t < b && b < this.rows) { this.top = t; this.bottom = b; } this.x = 0; this.y = 0; break; }
      case 's': this.saved = [this.x, this.y]; break;
      case 'u': this.restore(); break;
      case 'n': if (first === 6 && this.params.length === 1 && this.allow()) this.reply(`\u001b[${this.y + 1};${this.x + 1}R`); break;
      case 'c': if (first === undefined || first < 0 || first === 0) { if (this.allow()) this.reply('\u001b[?1;2c'); } break;
      case 'h': case 'l': if (this.priv === '?') for (const mode of this.params) this.mode(mode, final === 'h'); break;
      default: break;                                                  // colours (m) and everything else: dropped
    }
  }

  mode(mode, on) {
    if (mode === 25) this.cursorOn = on;
    else if (mode === 1) this.appCursor = on;
    else if (mode === 2004) this.bracketed = on;
    else if (mode === 1049 || mode === 47 || mode === 1047) {
      if (on && this.grid === this.main) { this.saved = [this.x, this.y]; this.alt = this.blank(); this.grid = this.alt; this.top = 0; this.bottom = this.rows - 1; }
      else if (!on && this.grid === this.alt) { this.grid = this.main; this.alt = null; this.top = 0; this.bottom = this.rows - 1; this.restore(); }
    }
  }

  eraseLine(mode) {
    const row = this.grid[this.y];
    const [from, to] = mode === 0 ? [this.x, this.cols] : mode === 1 ? [0, this.x + 1] : [0, this.cols];
    for (let i = from; i < to; i++) row[i] = ' ';
  }

  eraseDisplay(mode) {
    if (mode === 3) { if (this.grid === this.main) { this.scrollback = []; this.backVersion++; } return; }
    if (mode === 2) { for (let y = 0; y < this.rows; y++) this.grid[y] = this.blankRow(); return; }
    this.eraseLine(mode);
    if (mode === 0) for (let y = this.y + 1; y < this.rows; y++) this.grid[y] = this.blankRow();
    else for (let y = 0; y < this.y; y++) this.grid[y] = this.blankRow();
  }

  /** The scrollback as text (only on the main screen), one line each; joined again only when it changed. */
  backText() {
    if (this.grid !== this.main || this.scrollback.length === 0) return '';
    if (this.backCache?.version !== this.backVersion) this.backCache = { version: this.backVersion, text: this.scrollback.join('\n') + '\n' };
    return this.backCache.text;
  }

  /** The row of the screen as text, without its trailing blanks. */
  rowText(y) { return rowString(this.grid[y]); }

  /** The whole text, scrollback first, and the row of the cursor in it (for tests and for a copy of everything). */
  text() {
    const back = this.grid === this.main ? this.scrollback : [];
    const lines = back.concat(this.grid.map(rowString));
    return { text: lines.join('\n'), cursorRow: back.length + this.y };
  }

  /** True when every promise of the grid holds (the tests and the fuzz look at this). */
  sound() {
    const ok = (grid) => grid.length === this.rows && grid.every((row) => row.length === this.cols);
    return ok(this.main) && (this.alt === null || ok(this.alt)) && (this.grid === this.main || this.grid === this.alt)
      && this.x >= 0 && this.x < this.cols && this.y >= 0 && this.y < this.rows
      && this.top >= 0 && this.top <= this.bottom && this.bottom < this.rows
      && this.scrollback.length <= this.scrollCap;
  }
}

/**
 * The output that waits to be shown, worked off in slices: run() takes chunks off the front until sliceMs are spent and says whether more is waiting, so the page can yield between slices. Bytes are not copied
 * (a big piece is read through views). Over the cap, push() refuses and empties the queue: the caller asks the server afresh (nothing grows without end).
 */
export class Pump {
  constructor(screen, options = {}) {
    this.screen = screen;
    this.cap = options.cap ?? LIMITS.pendingCap;
    this.chunk = options.chunk ?? LIMITS.sliceChunk;
    this.sliceMs = options.sliceMs ?? LIMITS.sliceMs;
    this.now = options.now || (() => performance.now());
    this.queue = []; this.head = 0; this.queued = 0;
  }

  get waiting() { return this.queued; }

  /** Queues bytes; mute: they are old output shown again, so the screen answers none of their questions. */
  push(bytes, mute = false) {
    if (!bytes.length) return true;
    if (this.queued + bytes.length > this.cap) { this.clear(); return false; }
    this.queue.push({ bytes, mute });
    this.queued += bytes.length;
    return true;
  }

  clear() { this.queue = []; this.head = 0; this.queued = 0; }

  /** Works for about sliceMs; true when more waits. */
  run() {
    const start = this.now();
    while (this.queue.length) {
      const front = this.queue[0].bytes;
      const end = Math.min(front.length, this.head + this.chunk);
      this.screen.muted = this.queue[0].mute;
      this.screen.write(front.subarray(this.head, end));
      this.screen.muted = false;
      this.queued -= end - this.head;
      if (end >= front.length) { this.queue.shift(); this.head = 0; } else this.head = end;
      if (this.now() - start >= this.sliceMs) break;
    }
    return this.queue.length > 0;
  }
}

/**
 * The keys and answers that wait to be sent: in order, one post at a time, pieces of at most `piece` characters. Over the cap a new text is refused WHOLE (add() says 'full'; nothing is cut or moved). When a post
 * fails the queue stops for good: what waits is dropped, add() says 'lost', and onLost() is called once; a half command must never go on. send(piece) answers a promise of true when the server took it.
 */
export class InputQueue {
  constructor(send, options = {}) {
    this.send = send;
    this.cap = options.cap ?? LIMITS.inputCap;
    this.piece = options.piece ?? LIMITS.inputPiece;
    this.onLost = options.onLost || (() => {});
    this.text = ''; this.busy = false; this.dead = false;
  }

  get waiting() { return this.text.length; }

  add(text) {
    if (this.dead) return 'lost';
    if (!text) return 'ok';
    if (this.text.length + text.length > this.cap) return 'full';
    this.text += text;
    if (!this.busy) this.drain();
    return 'ok';
  }

  async drain() {
    this.busy = true;
    try {
      while (this.text && !this.dead) {
        const piece = this.text.slice(0, this.piece);
        this.text = this.text.slice(piece.length);
        let ok = false;
        try { ok = (await this.send(piece)) === true; } catch { ok = false; }
        if (!ok) { this.lose(); return; }
      }
    } finally { this.busy = false; }
  }

  lose() {
    if (this.dead) return;
    this.dead = true; this.text = '';
    this.onLost();
  }

  /** Stops it for a session that is over. */
  stop() { this.dead = true; this.text = ''; }
}
