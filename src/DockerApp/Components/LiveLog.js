// <dk-livelog> (stopgap: belongs in base (CODE-07), base decision 447; CODE-06): a live log. The server wrote the first lines as a plain list, so without this file the page is that list and a download link.
// With it the element follows the server-sent event "log" of the address in data-stream (stream.js: one connection per address for the page); each event's data is {"t","text","level"} and is appended as a line at the bottom.
//   follow   the view follows the end only while it is at the end; a person who scrolled up keeps their place
//   pause    lines wait (and are counted: data-waiting has {n}) until resume, which shows them and goes to the end
//   find     the box hides the lines without the word, in the page, with no trip to the server
//   times    the switch shows or hides the times; the choice is kept in the browser (localStorage)
//   max      beyond data-max lines the oldest drop off at the top
// A line is built with textContent only (SEC-05). Every word comes from a data- attribute the server wrote (I18N-01); no text of ours lives here.
import { h, icon, word } from '../c/dom.js';
import { subscribe } from '../c/stream.js';

const KEY = 'dk.livelog.time';
const LEVELS = { info: '', warn: 'WARN', error: 'ERROR' };
const NEAR_END = 24;

class DkLiveLog extends HTMLElement {
  #list = null;
  #empty = null;
  #pause = null;
  #waiting = null;
  #off = null;
  #queue = [];
  #paused = false;
  #max = 2000;
  #last = '';
  #find = '';

  connectedCallback() {
    this.#list = this.querySelector('.dk-lg-list');
    this.#empty = this.querySelector('.dk-lg-empty');
    this.#waiting = this.querySelector('.dk-lg-waiting');
    if (!this.#list) return;
    this.#max = Number.parseInt(this.dataset.max, 10) || 2000;
    this.#last = this.dataset.last || '';
    this.#pause = this.querySelector('[data-act=pause]');
    if (this.#pause) this.#pause.addEventListener('click', () => (this.#paused ? this.resume() : this.pause()));
    const time = this.querySelector('[data-act=time]');
    if (time) {
      const on = this.#stored() !== 'off';
      this.#times(time, on);
      time.addEventListener('click', () => this.#times(time, !time.getAttribute('aria-pressed').startsWith('t')));
    }
    const find = this.querySelector('[data-find]');
    if (find) find.addEventListener('input', () => { this.#find = find.value.trim().toLowerCase(); this.#filter(); });
    this.#trim();
    this.#toEnd();
    requestAnimationFrame(() => this.#toEnd());
    if (this.dataset.stream) this.#off = subscribe(this.dataset.stream, 'log', (data) => this.#event(data));
    this.#paint();
  }

  disconnectedCallback() {
    if (this.#off) { this.#off(); this.#off = null; }
  }

  get paused() { return this.#paused; }

  pause() { this.#paused = true; this.#paint(); }

  resume() {
    this.#paused = false;
    const waiting = this.#queue;
    this.#queue = [];
    for (const line of waiting) this.#put(line);
    this.#paint();
    this.#toEnd();
  }

  #stored() {
    try { return localStorage.getItem(KEY); } catch (error) { return null; }
  }

  #times(button, on) {
    this.classList.toggle('no-time', !on);
    button.setAttribute('aria-pressed', String(on));
    try { localStorage.setItem(KEY, on ? 'on' : 'off'); } catch (error) { /* a browser without storage forgets the choice */ }
  }

  #event(data) {
    let line;
    try { line = JSON.parse(data); } catch (error) { return; }
    if (!line || typeof line.text !== 'string' || typeof line.t !== 'string') return;
    // the first lines of the page may already hold what the stream repeats: a line that is not newer than the last one is not shown twice
    if (line.t && this.#last && line.t <= this.#last) return;
    if (line.t) this.#last = line.t;
    const level = Object.hasOwn(LEVELS, line.level) ? line.level : 'info';
    if (this.#paused) {
      this.#queue.push({ t: line.t, text: line.text, level });
      if (this.#queue.length > this.#max) this.#queue.shift();
      this.#paint();
      return;
    }
    const follow = this.#atEnd();
    this.#put({ t: line.t, text: line.text, level });
    if (follow) this.#toEnd();
  }

  #put(line) {
    const item = h('li', { class: 'dk-lg-line', 'data-level': line.level, 'data-t': line.t },
      h('span', { class: 'dk-lg-t', text: line.t.length >= 19 && line.t[10] === 'T' ? line.t.slice(11, 19) : '' }),
      h('span', { class: 'dk-lg-l', text: LEVELS[line.level] }),
      h('span', { class: 'dk-lg-m', text: line.text }));
    if (this.#find && !line.text.toLowerCase().includes(this.#find)) item.hidden = true;
    this.#list.append(item);
    this.#trim();
    this.#showEmpty();
  }

  #trim() {
    while (this.#list.children.length > this.#max) this.#list.firstElementChild.remove();
  }

  #filter() {
    for (const item of this.#list.children) {
      const text = item.querySelector('.dk-lg-m')?.textContent.toLowerCase() ?? '';
      item.hidden = this.#find !== '' && !text.includes(this.#find);
    }
    this.#showEmpty();
    this.#toEnd();
  }

  #showEmpty() {
    if (!this.#empty) return;
    const shown = [...this.#list.children].some((item) => !item.hidden);
    this.#empty.hidden = shown;
    if (!shown && this.#list.children.length) this.#empty.textContent = word(this, 'noMatch');
  }

  #atEnd() { return this.#list.scrollHeight - this.#list.scrollTop - this.#list.clientHeight < NEAR_END; }

  #toEnd() { this.#list.scrollTop = this.#list.scrollHeight; }

  #paint() {
    this.classList.toggle('paused', this.#paused);
    if (this.#pause) {
      this.#pause.replaceChildren(icon(this, this.#paused ? 'play' : 'pause'), h('span', { text: word(this, this.#paused ? 'resume' : 'pause') }));
      this.#pause.setAttribute('aria-pressed', String(this.#paused));
    }
    if (this.#waiting) this.#waiting.textContent = this.#queue.length ? word(this, 'waiting').replace('{n}', String(this.#queue.length)) : '';
  }
}

customElements.define('dk-livelog', DkLiveLog);
