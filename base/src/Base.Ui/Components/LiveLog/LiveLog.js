// <b-log>: a log that follows the app's live stream (CODE-06, decision 447). The server wrote the first lines (LogView), so without script it is the plain log. With script: each event "log" of the stream (stream.js, one connection per address)
// is ONE line {t, text, level}; it is written as the server writes a line (span.ll, the level as its word from data- attributes, every value as text) and appended at the bottom. The box scrolls along only while it stands at the bottom.
// Pause keeps the lines in a queue (counted) until resume; the search hides the lines in the page that do not hold its words; the times switch is kept in this browser; lines beyond data-max drop off at the top.
import { h, icon, word } from './dom.js';
import { subscribe } from './stream.js';

const LEVELS = ['debug', 'info', 'warn', 'error'];
const TIMES = 'b-log:times';
const NEAR = 24;

class BLog extends HTMLElement {
  #box = null;
  #toggle = null;
  #waiting = null;
  #search = null;
  #times = null;
  #off = null;
  #queue = [];
  #paused = false;
  #max = 2000;
  #needle = '';

  connectedCallback() {
    this.#box = this.querySelector('.logv');
    if (!this.#box) return;
    this.#toggle = this.querySelector('.log-toggle');
    this.#waiting = this.querySelector('.feed-waiting');
    this.#search = this.querySelector('.log-search');
    this.#times = this.querySelector('.log-times');
    this.#max = Number.parseInt(this.dataset.max, 10) || 2000;
    this.#toggle?.addEventListener('click', () => (this.#paused ? this.resume() : this.pause()));
    this.#search?.addEventListener('input', () => { this.#needle = this.#search.value.trim().toLowerCase(); for (const line of this.#box.children) this.#filter(line); });
    let shown = true;
    try { shown = localStorage.getItem(TIMES) !== 'off'; } catch { /* a closed store: shown */ }
    this.#showTimes(shown);
    this.#times?.addEventListener('click', () => {
      const next = this.classList.contains('no-times');
      this.#showTimes(next);
      try { localStorage.setItem(TIMES, next ? 'on' : 'off'); } catch { /* for this visit only */ }
    });
    this.#box.scrollTop = this.#box.scrollHeight;
    this.#paint();
    this.#off = subscribe(this.dataset.stream, 'log', (data) => this.add(data));
  }

  disconnectedCallback() {
    if (this.#off) { this.#off(); this.#off = null; }
  }

  /** Appends one line from the JSON of an event (or, while paused, queues it). */
  add(data) {
    let v;
    try { v = JSON.parse(data); } catch { return; }
    if (!v || typeof v.text !== 'string') return;
    const level = LEVELS.includes(v.level) ? v.level : 'info';
    const line = h('span', { class: 'll ll-' + level },
      typeof v.t === 'string' && v.t ? h('span', { class: 'll-t', text: v.t }) : null,
      h('span', { class: 'll-l', text: word(this, 'l' + level) }),
      h('span', { class: 'll-x', text: v.text }));
    if (this.#paused) {
      this.#queue.push(line);
      if (this.#queue.length > this.#max) this.#queue.shift();
      this.#paint();
      return;
    }
    this.#append([line]);
  }

  pause() { this.#paused = true; this.#paint(); }

  resume() {
    this.#paused = false;
    const waiting = this.#queue;
    this.#queue = [];
    this.#append(waiting);
    this.#paint();
  }

  #append(lines) {
    if (!lines.length) return;
    const box = this.#box;
    const atBottom = box.scrollHeight - box.scrollTop - box.clientHeight < NEAR;
    for (const line of lines) { this.#filter(line); box.append(line); }
    while (box.children.length > this.#max) box.firstElementChild.remove();
    if (atBottom) box.scrollTop = box.scrollHeight;
  }

  #filter(line) { line.hidden = this.#needle !== '' && !line.textContent.toLowerCase().includes(this.#needle); }

  #showTimes(on) {
    this.classList.toggle('no-times', !on);
    this.#times?.setAttribute('aria-pressed', String(on));
  }

  #paint() {
    this.classList.toggle('paused', this.#paused);
    if (this.#toggle) {
      this.#toggle.replaceChildren(icon(this, this.#paused ? 'play' : 'pause'), h('span', { text: word(this, this.#paused ? 'resume' : 'pause') }));
      this.#toggle.setAttribute('aria-pressed', String(this.#paused));
      this.#toggle.title = word(this, this.#paused ? 'resume' : 'pause');     // on a phone the button is its icon
    }
    if (this.#waiting) this.#waiting.textContent = this.#queue.length ? word(this, 'waiting').replace('{n}', String(this.#queue.length)) : '';
  }
}

customElements.define('b-log', BLog);
