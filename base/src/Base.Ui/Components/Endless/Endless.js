// <b-endless>: a view that goes on in both directions, sideways (data-axis="x") or down (CODE-06). Without it the view shows the one stretch the server wrote and the bar above it is plain links.
//  1. The stretch before and the one after load when the edge comes near: data-before and data-after are Parts of this server that answer one box with the next elements (data-key) and the address of the part behind them.
//     What the person looks at stays where it is. A failure ends the loading on that side; the links of the bar still work.
//  2. The bar of the calendar (.calbar[data-for] = this id) follows: its date is the stretch in the middle, its arrows and the keys left and right go one stretch, Today goes to today; the address of the page is the stretch on the screen,
//     and the other links of the bar take its day along.
//  3. On a phone the strip of days (.endless-strips) marks the day on the screen; a press on a day goes there.
//  4. The page does not grow without end: at rest the stretches more than KEEP away from the one on the screen leave the page (their pictures and scripts with them) and only their markup is kept; coming near again puts them back
//     without asking the server.
//  5. data-phone-axis="x": on a phone a view that runs down stands sideways, one stretch to a screen. data-wheel: the wheel scrolls a sideways view: a notch goes on by one day (.rb-day), a trackpad follows the fingers and rests at a day.
// The words come from the server (data-long, data-short).
import { fragment, styled } from './dom.js';

const LIMIT_MS = 20000;
const KEEP = 6;               // stretches on each side of the one on the screen that stay in the page
const TRIES = 5;
const REST_MS = 1000;         // no scrolling for so long before stretches are put away
const PHONE = matchMedia('(max-width: 599px)');
const DAYS = '.rb-day';       // where a wheel rests
const TYPING = 'input, textarea, select, [contenteditable], dialog, .menu, [role=listbox]';

// to a place, not by a way: a scrollBy has a direction, and a view that snaps then goes on to the next day when it stands half a pixel past this one
const shift = (view, x, y) => view.scrollTo({ left: view.scrollLeft + x, top: view.scrollTop + y, behavior: 'instant' });

class BEndless extends HTMLElement {
  #view = null;
  #items = null;
  #strips = null;
  #x = false;
  #run = { before: null, after: null };
  #tries = { before: 0, after: 0 };       // failed answers in a row, and when the next may be asked for
  #later = { before: 0, after: 0 };
  #sizes = null;
  #top = -1;
  #away = { before: [], after: [] };      // the stretches put away on each side, the nearest one last: { items, strips } as markup
  #moving = 0;
  #aim = '';
  #frame = 0;
  #timer = 0;
  #rest = 0;
  #key = '';
  #day = null;
  #wish = null;                           // where the view should have opened, while the stretch after it is not there yet to scroll so far (a short week)
  #to = null;                             // where the wheel is running to, as a place of the view
  #glide = 0;
  #calm = 0;
  #onWide = () => {
    const x = this.#axis;
    if (x === this.#x || !this.#view) return;
    this.#x = x;
    const spot = this.#spot(this.#key);
    if (spot) this.#go(spot, false); else this.#look();
  };
  #onWheel = (e) => this.#wheel(e);
  #finger = false;                        // a finger is on the view or its strip
  #moved = 0;                             // when it last scrolled
  #onFinger = (e) => { this.#finger = e.touches.length > 0; this.#moved = performance.now(); };
  #onMove = () => { this.#moved = performance.now(); this.#onScroll(); };
  #onScroll = () => { if (!this.#frame) this.#frame = requestAnimationFrame(() => { this.#frame = 0; this.#look(); }); };
  #onEnd = () => { this.#moving = 0; this.#onScroll(); };
  #onBar = (e) => this.#bar(e);
  // a card that swapped itself (Swap.js) left the address of its own stretch: back to the one on the screen
  #onSwap = () => setTimeout(() => { if (this.isConnected) this.#here(this.#head(this.#key)); });
  #onKey = (e) => {
    if (e.defaultPrevented || e.altKey || e.ctrlKey || e.metaKey || e.shiftKey || (e.key !== 'ArrowLeft' && e.key !== 'ArrowRight') || e.target.closest?.(TYPING)) return;
    e.preventDefault();
    this.#step(e.key === 'ArrowLeft' ? 'before' : 'after');
  };

  connectedCallback() {
    this.#view = this.querySelector('.endless-view');
    this.#items = this.querySelector('.endless-items');
    this.#strips = this.querySelector('.endless-strips');
    if (!this.#view || !this.#items) return;
    this.#x = this.#axis;
    if (this.dataset.phoneAxis) PHONE.addEventListener('change', this.#onWide);
    if ('wheel' in this.dataset) this.#view.addEventListener('wheel', this.#onWheel, { passive: false });
    this.#view.addEventListener('scroll', this.#onMove, { passive: true });
    for (const name of ['touchstart', 'touchend', 'touchcancel']) for (const el of [this.#view, this.#strips]) el?.addEventListener(name, this.#onFinger, { passive: true });
    this.#view.addEventListener('scrollend', this.#onEnd);
    this.#strips?.addEventListener('scroll', this.#onMove, { passive: true });
    this.#strips?.addEventListener('click', this.#onBar);
    addEventListener('resize', this.#onScroll);
    document.addEventListener('keydown', this.#onKey);
    document.addEventListener('click', this.#onBar);
    document.addEventListener('base-swapped', this.#onSwap);      // the card may have left the page with its form
    if (this.classList.contains('to-foot')) {      // it reaches to the foot of the window whatever stands above it: the stylesheet's height is a good guess, this is the measure
      this.#sizes = new ResizeObserver(() => this.#fit());
      this.#sizes.observe(this.parentElement);
      this.#fit();
    }
    const named = location.hash.length > 1 ? this.#items.querySelector(`#${CSS.escape(location.hash.slice(1))}`) : null;
    const spot = named ? (this.#x ? named.closest('[data-key]') : named) : this.#spot(this.#items.querySelector('[data-key]')?.dataset.key);
    if (spot) { this.#go(spot, false); this.#down(spot, false); if (Math.abs(this.#edge(spot)) > 2) this.#wish = spot; }
    for (const name of ['wheel', 'pointerdown', 'keydown']) this.#view.addEventListener(name, () => { this.#wish = null; }, { passive: true });      // the person moved: the wish is over
    this.#look();
  }

  disconnectedCallback() {
    removeEventListener('resize', this.#onScroll);
    PHONE.removeEventListener('change', this.#onWide);
    this.#sizes?.disconnect();
    if (this.#glide) cancelAnimationFrame(this.#glide);
    clearTimeout(this.#calm);
    this.#glide = 0;
    document.removeEventListener('keydown', this.#onKey);
    document.removeEventListener('click', this.#onBar);
    document.removeEventListener('base-swapped', this.#onSwap);
    if (this.#frame) cancelAnimationFrame(this.#frame);
    clearTimeout(this.#timer);
    clearTimeout(this.#rest);
    this.#frame = 0;
  }

  get #axis() { return (PHONE.matches && this.dataset.phoneAxis || this.dataset.axis) === 'x'; }

  #fit() {
    const top = Math.round(this.#view.getBoundingClientRect().top + scrollY) + (matchMedia('(min-width: 900px)').matches ? 8 : 0);       // a little air under trays; below 900 px it goes on behind the bar of places
    if (top === this.#top) return;
    this.#top = top;
    this.style.setProperty('--endless-free', top + 'px');
  }

  /* ---- places ---- */
  get #size() { return this.#x ? this.#view.clientWidth - this.#rail : this.#view.clientHeight; }
  get #rail() { return this.#x ? this.#items.querySelector(':scope > .rw-hours')?.offsetWidth ?? 0 : 0; }
  get #at() { return this.#x ? this.#view.scrollLeft : this.#view.scrollTop; }
  #edge(el) {
    const a = el.getBoundingClientRect(), b = this.#view.getBoundingClientRect();
    return this.#x ? a.left - b.left - this.#rail : a.top - b.top;
  }
  #elements() { return [...this.#items.querySelectorAll(':scope > [data-key]')]; }
  #head(key) { return this.#items.querySelector(`:scope > [data-key="${CSS.escape(key)}"][data-long]`); }
  // one day fills the view: a phone
  get #single() { const el = this.#items.querySelector(':scope > [data-key]'); return this.#x && el !== null && el.offsetWidth > this.#size * 0.6; }

  // where a stretch is entered: at today when it has it (a phone's one day; the row of today in a list), else at its start
  #spot(key) {
    const head = key ? this.#head(key) : null;
    if (!head) return null;
    if (!head.dataset.today) return head;
    if (this.#x) {
      if (this.#single) return this.#items.querySelector(':scope > .today') ?? head;
      const today = head.querySelector(':scope > .today');          // a week wider than the window that would hide today is entered at today
      return today && today.getBoundingClientRect().right - head.getBoundingClientRect().left > this.#size + 2 ? today : head;
    }
    return (head.querySelector('.mgrid') ? null : head.querySelector('.srow:has(> .today), .prog-day.today')) ?? head;       // a month is entered at its grid
  }

  // the view runs to a place (a browser without scrollend: at most this long)
  get #running() { return this.#moving > 0 && performance.now() - this.#moving < 1200; }

  #go(el, smooth) {
    this.#stop();
    this.#aim = el.closest('[data-key]')?.dataset.key ?? '';
    const by = this.#edge(el);
    if (Math.abs(by) < 2) return;
    const calm = !smooth || matchMedia('(prefers-reduced-motion: reduce)').matches;
    if (!calm) this.#moving = performance.now();
    // to a place, not by a way: on a phone, where every day is a stop (scroll-snap-stop), a way of several days would end at the first one
    this.#view.scrollTo({ [this.#x ? 'left' : 'top']: this.#at + by, behavior: calm ? 'instant' : 'smooth' });
    if (calm) this.#look();
  }

  // a phone's week scrolls by itself: down to its today
  #down(spot, smooth) {
    const day = this.#single ? spot.querySelector(':scope > .today') : null;
    if (day) spot.scrollTo({ top: day.offsetTop - spot.offsetTop - 6, behavior: smooth && !matchMedia('(prefers-reduced-motion: reduce)').matches ? 'smooth' : 'instant' });
  }

  /* ---- what is on the screen ---- */
  #look() {
    if (!this.isConnected) return;
    this.#near();
    const all = this.#elements();
    if (!all.length) return;
    const middle = this.#x ? this.#size / 2 : this.#strips ? Math.min(90, this.#size * 0.35) : this.#size * 0.35;     // days with a strip above: the one at the top, however short it is
    let now = all[0];
    for (const el of all) { if (this.#edge(el) <= middle) now = el; else break; }
    if (this.#strips && this.#stripped && now !== this.#day) this.#markDay(now);
    if (now.dataset.key !== this.#key) this.#name(now.dataset.key);
    clearTimeout(this.#rest);
    this.#rest = setTimeout(() => this.#tidy(), REST_MS);
  }

  #name(key) {
    const head = this.#head(key);
    if (!head) return;
    const first = this.#key === '';
    this.#key = key;
    if (first) return;                          // the server wrote the bar and the address of the first stretch
    const bar = this.#follower();
    if (bar) {
      const long = bar.querySelector('.calbar-long'), short = bar.querySelector('.calbar-short');
      if (long) long.textContent = head.dataset.long;
      if (short) short.textContent = head.dataset.short;
    }
    clearTimeout(this.#timer);
    this.#timer = setTimeout(() => {
      this.#here(head);
      const day = head.dataset.today || key;
      for (const link of bar?.querySelectorAll('.calbar-end a[href]') ?? []) { const to = new URL(link.href); to.searchParams.set('day', day); link.href = to; }
    }, 200);
  }

  #here(head) {
    const here = head ? new URL(head.dataset.href, location.href) : null;
    if (here && here.origin === location.origin && here.href !== location.href) history.replaceState(history.state, '', here);
  }

  #markDay(el) {
    this.#day = el;
    if (!this.#strips) return;
    for (const link of this.#strips.querySelectorAll('a')) {
      const on = link.hash === `#${el.id}`;
      link.classList.toggle('on', on);
      if (on) { link.setAttribute('aria-current', 'page'); const strip = link.closest('.endless-strip'); this.#strips.scrollTo({ left: strip.offsetLeft, behavior: 'smooth' }); }
      else link.removeAttribute('aria-current');
    }
  }

  // the strip above is the one of days: beside a phone's one day, and beside days that run down
  get #stripped() { return this.#single || !this.#x; }

  #follower() { return document.querySelector(`.calbar[data-for="${CSS.escape(this.id)}"]`); }

  /* ---- the bar, the keys, the strip ---- */
  #bar(e) {
    if (e.defaultPrevented || e.ctrlKey || e.metaKey || e.shiftKey || e.button) return;
    const link = e.target.closest?.('a[href]');
    if (!link) return;
    if (this.#strips?.contains(link)) {
      if (link.hash.length < 2) return;
      e.preventDefault();
      this.#reach(link.hash.slice(1)).then((there) => { if (!there) location.assign(link.href); });
      return;
    }
    const bar = link.closest('.calbar');
    if (!bar || bar.dataset.for !== this.id) return;
    if (link.matches('.calbar-today')) {
      const head = this.#items.querySelector(':scope > [data-today]');
      if (head) { e.preventDefault(); const spot = this.#spot(head.dataset.key); this.#go(spot, true); this.#down(spot, true); }
      return;
    }
    if (!link.closest('.calbar-step')) return;
    const side = link.matches(':first-child') ? 'before' : 'after';
    if (!this.dataset[side] && !this.#away[side].length && !this.#beside(side)) return;
    e.preventDefault();
    this.#step(side).then((moved) => { if (!moved) location.assign(link.href); });
  }

  // the first element of the stretch beside the one on the screen, or beside the one the view is running to (a second press while it runs goes one further)
  #beside(side) {
    const keys = [...new Set(this.#elements().map((el) => el.dataset.key))];
    const key = keys[keys.indexOf(this.#running && this.#aim || this.#key) + (side === 'before' ? -1 : 1)];
    return key ? this.#head(key) : null;
  }

  async #step(side) {
    const to = this.#beside(side) ?? (await this.#more(side) ? this.#beside(side) : null);
    if (!to) return false;
    this.#go(to, true);
    return true;
  }

  // to a day of the strip, which may not be there yet (the days of a week before the one the page opened at)
  async #reach(id) {
    for (let i = 0; i < 4; i++) {
      const day = this.#items.querySelector(`#${CSS.escape(id)}`);
      if (day) { this.#go(day, true); return true; }
      const first = this.#items.querySelector('[id^="d-"]');
      if (!first || !await this.#more(id < first.id ? 'before' : 'after')) return false;
    }
    return false;
  }

  /* ---- more ---- */
  #near() {
    // while the view runs to a place nothing is put in before it (that would stop it); the end of the run looks again
    const far = this.#size * (this.#single ? 2.5 : 0.95);
    const strip = this.#stripped ? this.#strips : null;
    const span = this.#x ? this.#view.scrollWidth - this.#view.clientWidth : this.#view.scrollHeight - this.#view.clientHeight;
    if ((!this.#running || this.#to !== null) && (this.#at < far || strip && strip.scrollLeft < strip.clientWidth / 2)) this.#more('before');
    if (span - this.#at < far || strip && strip.scrollWidth - strip.clientWidth * 1.5 < strip.scrollLeft) this.#more('after');
  }

  #more(side) {
    if (this.#away[side].length && side === 'before') {
      this.#run.before ??= this.#rested().then(() => { if (this.isConnected) this.#bring('before'); return true; }).finally(() => { this.#run.before = null; this.#onScroll(); });
      return this.#run.before;
    }
    if (this.#away[side].length) { this.#bring(side); return Promise.resolve(true); }
    if (!this.dataset[side] || performance.now() < this.#later[side]) return Promise.resolve(false);
    this.#run[side] ??= this.#fetch(side).finally(() => { this.#run[side] = null; this.#onScroll(); });
    return this.#run[side];
  }

  async #fetch(side) {
    try {
      const address = new URL(this.dataset[side], location.href);
      if (address.origin !== location.origin) throw new Error('days come from this server only');
      const answer = await fetch(address, { credentials: 'same-origin', headers: { 'X-Base-Part': '1', Accept: 'text/html' }, signal: AbortSignal.timeout(LIMIT_MS), redirect: 'error' });
      if (!answer.ok) throw new Error('status ' + answer.status);
      await styled(answer);                     // a stretch may bring a part the page did not have yet
      const box = fragment(await answer.text()).firstElementChild;
      if (!box || !this.isConnected) return false;
      const strips = [...box.children].filter((n) => n.matches('.endless-strip'));
      const items = [...box.children].filter((n) => n.matches('[data-key]'));
      if (side === 'before') await this.#rested();
      if (!this.isConnected) return false;
      this.#into(side, items, strips);
      if (box.dataset[side]) this.dataset[side] = box.dataset[side]; else delete this.dataset[side];
      this.#tries[side] = 0;
      return items.length > 0;
    } catch {
      // a slow or broken answer is asked for again, each time later; after TRIES the side ends and the arrows are links
      const tries = this.#tries[side] += 1;
      if (tries >= TRIES) { delete this.dataset[side]; return false; }
      this.#later[side] = performance.now() + 2000 * 2 ** tries;
      setTimeout(this.#onScroll, 2000 * 2 ** tries + 50);
      return false;
    }
  }

  // what comes in ahead moves the view by its room, and a view that a finger moves (or that still runs after it) does not take that: it would stand days away. So it waits for rest; the wheel's own way knows how to go on
  async #rested() {
    while (this.isConnected && this.#to === null && (this.#finger || performance.now() - this.#moved < 150)) await new Promise((r) => setTimeout(r, 50));
  }

  // what is far from the screen leaves the page. A stretch that holds the focus or something open stays, and so do those before it on that side
  #tidy() {
    if (!this.isConnected || this.#running || this.#finger || this.#run.before || this.#run.after) return;
    const keys = [...new Set(this.#elements().map((el) => el.dataset.key))], at = keys.indexOf(this.#key);
    if (at < 0) return;
    const far = { before: keys.slice(0, Math.max(0, at - KEEP)), after: keys.slice(at + KEEP + 1).reverse() };
    if (!far.before.length && !far.after.length) return;
    // the first thing of the stretch on the screen that can be seen keeps its place: sideways the hours may fold as well
    const top = this.#view.getBoundingClientRect().top;
    const here = this.#elements().filter((el) => el.dataset.key === this.#key);
    const mark = this.#x && !this.#single ? here.flatMap((el) => [...el.querySelectorAll('.rh.on')]).find((el) => el.getBoundingClientRect().top >= top) ?? here[0] : here[0];
    const was = mark.getBoundingClientRect(), strip = this.#strips && this.#day ? this.#stripOf([this.#day]) : null, stripWas = strip?.getBoundingClientRect().left;
    for (const side of ['before', 'after']) for (const key of far[side]) if (!this.#putAway(key, side)) break;
    const now = mark.getBoundingClientRect();
    if (Math.abs(now.left - was.left) > 0.5 || Math.abs(now.top - was.top) > 0.5) shift(this.#view, now.left - was.left, now.top - was.top);
    if (strip) { const by = strip.getBoundingClientRect().left - stripWas; if (Math.abs(by) > 0.5) shift(this.#strips, by, 0); }
  }

  #stripOf(nodes) { return [...this.#strips?.children ?? []].find((s) => nodes.some((n) => n.id && s.querySelector(`a[href$="#${CSS.escape(n.id)}"]`))) ?? null; }

  #putAway(key, side) {
    const items = this.#elements().filter((el) => el.dataset.key === key);
    if (items.some((el) => el.contains(document.activeElement) || el.querySelector('[open]'))) return false;
    const strip = this.#stripOf(items), others = strip && this.#elements().filter((el) => el.dataset.key !== key);
    const strips = strip && !others.some((el) => this.#stripOf([el]) === strip) ? [strip] : [];       // the strip of a week leaves with the last of its days and comes back with it
    for (const n of [...items, ...strips]) n.remove();         // before it is written down: a part that leaves the page tidies its own marks
    this.#away[side].push({ items: items.map((n) => n.outerHTML).join(''), strips: strips.map((n) => n.outerHTML).join('') });
    return true;
  }

  #bring(side) {
    const { items, strips } = this.#away[side].pop();
    this.#into(side, [...fragment(items).children], [...fragment(strips).children]);
    this.#onScroll();
  }

  #into(side, items, strips) {
    this.#put(this.#items, items, side, this.#view, () => this.#items.querySelector(':scope > [data-key]'));
    if (this.#strips) this.#put(this.#strips, strips, side, this.#strips, () => this.#strips.firstElementChild);
    if (side !== 'after' || !this.#wish) return;
    this.#go(this.#wish, false);
    if (!this.#wish.isConnected || Math.abs(this.#edge(this.#wish)) < 3) this.#wish = null;
  }

  // before: the elements come in ahead of the first one and the view moves by the room they took, so nothing on the screen moves
  #put(into, nodes, side, view, first) {
    if (side === 'after') { into.append(...nodes); return; }
    const anchor = first();
    if (!anchor) { into.prepend(...nodes); return; }
    const place = () => { const r = anchor.getBoundingClientRect(); return this.#x || view === this.#strips ? r.left : r.top; };
    const was = place();
    anchor.before(...nodes);
    const by = place() - was;
    if (Math.abs(by) > 0.5) shift(view, this.#x || view === this.#strips ? by : 0, this.#x || view === this.#strips ? 0 : by);
    if (view === this.#view && this.#to !== null) this.#to += by;
  }

  /* ---- the wheel of a sideways view ---- */
  #wheel(e) {
    if (!this.#x || PHONE.matches || e.ctrlKey || e.shiftKey || e.altKey || Math.abs(e.deltaX) >= Math.abs(e.deltaY)) return;
    e.preventDefault();
    clearTimeout(this.#calm);
    if (e.deltaMode === 0 && Math.abs(e.deltaY) < 50) {                // a trackpad: with the fingers, then to the nearest day
      this.#stop();
      this.classList.add('wheeling');              // no snapping while it runs
      this.#view.scrollLeft += e.deltaY;
      const on = e.deltaY > 0;
      this.#calm = setTimeout(() => {              // to the day it was going to; a small push goes back
        const days = this.#days(), at = this.#at, before = days.findLast((d) => d <= at) ?? at, after = days.find((d) => d > at) ?? at;
        this.#glideTo((on ? at - before : after - at) > (after - before) * 0.2 ? (on ? after : before) : (on ? before : after));
      }, 180);
      return;
    }
    this.classList.add('wheeling');
    const from = this.#to ?? this.#at, days = this.#days();
    const next = e.deltaY > 0 ? days.find((d) => d > from + 4) : days.findLast((d) => d < from - 4);
    if (next !== undefined) { this.#glideTo(next); return; }
    this.#calm = setTimeout(() => this.classList.remove('wheeling'), 160);
    // the edge of what is there: on as soon as the next stretch has come
    this.#more(e.deltaY > 0 ? 'after' : 'before').then((there) => {
      if (!there || this.#to !== null) return;
      const at = this.#at, more = this.#days(), to = e.deltaY > 0 ? more.find((d) => d > at + 4) : more.findLast((d) => d < at - 4);
      if (to !== undefined) this.#glideTo(to);
    });
  }

  // where the view rests at each day that is there, from the left
  #days() {
    const end = this.#view.scrollWidth - this.#view.clientWidth;
    return [...this.#items.querySelectorAll(DAYS)].map((el) => Math.round(this.#at + this.#edge(el))).filter((d) => d <= end);
  }

  #glideTo(to) {
    this.#to = to;
    if (matchMedia('(prefers-reduced-motion: reduce)').matches) { this.#view.scrollLeft = to; this.#to = null; this.classList.remove('wheeling'); return; }
    if (this.#glide) return;
    let at = this.#at, last = performance.now();
    const step = (now) => {
      if (this.#to === null || !this.isConnected) { this.#glide = 0; return; }
      if (Math.abs(this.#at - at) > 2) at = this.#at;                 // a stretch came in before it
      at += (this.#to - at) * (1 - Math.exp(-(now - last) / 70));
      last = now;
      if (Math.abs(this.#to - at) < 0.7) { this.#view.scrollLeft = this.#to; this.#glide = 0; this.#to = null; this.classList.remove('wheeling'); return; }
      this.#view.scrollLeft = at;
      this.#glide = requestAnimationFrame(step);
    };
    this.#glide = requestAnimationFrame(step);
  }

  #stop() {
    if (this.#glide) cancelAnimationFrame(this.#glide);
    this.#glide = 0;
    this.#to = null;
    this.classList.remove('wheeling');
  }
}

customElements.define('b-endless', BEndless);
