// <b-switch class="d-switch">: the app switcher of the desktop (decision 395, SHELL-03). It sits inside <b-desk> and adds modes to it, which are classes of the desk and custom properties, never a move of a window (a frame that moves in
// the document is loaded again, so a thumbnail or a card is the REAL window, kept alive, scaled down with CSS; an overlay of the stylesheet catches every press, so the program behind it never sees one):
//   PC     Alt+` (the key above Tab, with Shift backwards; Alt+Tab is the system's and the browser's and is never taken, decision 821): hold Alt, press the key again and again, let go of Alt to switch, Escape cancels;
//          Alt+O or the button of the menu bar opens the overview of all windows (arrows and Enter, a click on a window brings it forward, its close button closes it, Escape leaves).
//   Phone  the three navigation buttons (decision 851): Back (PhoneBack.js says what one press does), Home, and Open apps, which opens the cards (sideways to browse, up to close one, a tap to open it, "close all");
//          a program of the launcher opens in a window of the desk that fills the screen.
// A program that cannot be shown in a window (no data-frame) is not a card. Without this script nothing of it shows (PAGE-01: the windows, the launcher's recents and the button's place are server markup that works without it).
// Text is made with createElement and textContent (SEC-05); the words are what the server wrote into the element.
import { PHONE } from './PhoneShell.js';
import { isTextTarget } from './DeskKeys.js';
import { backStep, recentsOrder } from './PhoneBack.js';
import { still } from './glide.js';

const MODES = ['sw-over', 'sw-cards', 'sw-app'];
const Z0 = 5;
const SLOP = 10;                // px a press must move before it is a swipe
const GAP = 30;                 // px between thumbnails (the same numbers are in kit.css)
const PAD = { x: 32, top: 28, bottom: 100 };      // the room round the thumbnails; the foot leaves the dock free
const CLOSE_MS = 220;           // the time a card needs to leave (kit.css)

const z = (win) => parseInt(win.style.zIndex, 10) || Z0;
const round3 = (v) => Math.round(v * 1000) / 1000;

class BSwitch extends HTMLElement {
  #desk = null;
  #work = null;
  #strip = null;
  #mq = null;
  #observer = null;
  #list = [];                   // the windows of the strip, most recent first
  #pick = 0;                    // the chosen one: an index of the strip, or of the windows of a mode
  #open = false;                // the strip shows (Alt is held)
  #press = null;                // a swipe on a card
  #quiet = false;               // the click that follows a swipe is not a tap
  #hidden = null;               // the window that lay behind the home screen when the phone was turned

  connectedCallback() {
    this.#desk = this.closest('b-desk');
    this.#work = this.#desk?.querySelector('.d-work') ?? null;
    this.#strip = this.querySelector('.d-altab');
    if (!this.#desk || !this.#work || !this.#strip) return;
    this.#mq = matchMedia(PHONE);
    if (!this.#mq.matches) this.#desk.classList.remove('sw-app');      // the server wrote it for a phone that is wide now (a turned phone, decision 1132)
    this.#mq.addEventListener('change', this.#resized);
    addEventListener('resize', this.#turned);
    this.#desk.addEventListener('click', this.#click);
    this.#desk.addEventListener('pointerdown', this.#down);
    this.#desk.addEventListener('pointermove', this.#move);
    this.#desk.addEventListener('pointerup', this.#up);
    this.#desk.addEventListener('pointercancel', this.#cancelPress);
    addEventListener('keydown', this.#keydown, true);
    addEventListener('keyup', this.#keyup, true);
    addEventListener('blur', this.#cancel);
    document.addEventListener('click', this.#launcher);
    this.#work.addEventListener('scroll', this.#scrolled, { passive: true });
    this.#observer = new MutationObserver(() => this.#fit());
    this.#observer.observe(this.#work, { childList: true });
    addEventListener('popstate', this.#pop);
    document.addEventListener('pointerdown', this.#edgeDown);
    document.addEventListener('pointerdown', this.#navDown, true);
    const nav = this.#desk?.querySelector('.p-nav');
    if (nav) nav.style.touchAction = 'none';
    document.addEventListener('pointerup', this.#edgeUp);
    document.addEventListener('pointercancel', this.#edgeCancel);
    this.#guard();
  }

  disconnectedCallback() {
    this.#mq?.removeEventListener('change', this.#resized);
    removeEventListener('resize', this.#turned);
    this.#desk?.removeEventListener('click', this.#click);
    this.#desk?.removeEventListener('pointerdown', this.#down);
    this.#desk?.removeEventListener('pointermove', this.#move);
    this.#desk?.removeEventListener('pointerup', this.#up);
    this.#desk?.removeEventListener('pointercancel', this.#cancelPress);
    removeEventListener('keydown', this.#keydown, true);
    removeEventListener('keyup', this.#keyup, true);
    removeEventListener('blur', this.#cancel);
    document.removeEventListener('click', this.#launcher);
    this.#work?.removeEventListener('scroll', this.#scrolled);
    this.#observer?.disconnect();
    removeEventListener('popstate', this.#pop);
    document.removeEventListener('pointerdown', this.#edgeDown);
    document.removeEventListener('pointerdown', this.#navDown, true);
    document.removeEventListener('pointerup', this.#edgeUp);
    document.removeEventListener('pointercancel', this.#edgeCancel);
  }

  // ---- Back on a phone (decision 467) ----

  // the page's own entry is marked "base" and an entry "top" is put on it; the person always stands on "top", so Back lands on "base" and never on the page before (a sign-in, say)
  #guard() {
    if (!this.#phone || history.state?.bdesk) return;
    history.replaceState({ ...(history.state ?? {}), bdesk: 'base' }, '');
    history.pushState({ bdesk: 'top' }, '');
  }

  #pop = () => {
    if (!this.#phone || history.state?.bdesk !== 'base') return;
    this.#back();
    history.pushState({ bdesk: 'top' }, '');
  };

  // what Back does (decision 851, the order is PhoneBack.js): the panel that is open, the editing of the home screen, the open apps, then the program in front steps back a page and, with none left, the home screen shows; the program stays
  // in the overview (it is hidden, not closed); nothing at the home screen. `page`: the button asks the program for one level up first; the browser's own Back has done that already.
  #back(page = false) {
    const panels = [...document.querySelectorAll(':popover-open')];
    const home = document.querySelector('b-home');
    const step = backStep({ panels: panels.length, editing: !!home?.editing, mode: this.#mode, page });
    if (step === 'panel') panels.at(-1).hidePopover();
    else if (step === 'edit') home.edit(false);
    else if (step === 'cards' || step === 'home') this.#leave();
    else if (step === 'page' && !this.#desk.stepBack(this.#front())) this.#leave();      // decision 1135
  }

  // Home: whatever is open closes, the home screen shows at its top
  #goHome() {
    this.#leave();
    document.querySelectorAll(':popover-open').forEach((p) => { try { p.hidePopover(); } catch { /* gone */ } });
    const home = document.querySelector('b-home');
    home?.edit(false);
    home?.querySelector('.l-scroll')?.scrollTo({ top: 0 });
  }

  // "close all": every program goes, then the cards, and the home screen shows
  #clearAll() {
    const all = this.#phone ? this.#desk.windows() : this.#windows();
    for (const win of all) this.#closeCard(win, false);
    const home = () => { if (this.#mode === 'sw-cards') this.#leave(); };
    if (still()) home(); else setTimeout(home, CLOSE_MS + 40);
  }

  // a press on the navigation outside an open panel closes the panel by itself (light dismiss) before the click comes: the panels that were open at the press are kept, so that press is one step, not two
  #panelsAtPress = null;

  #navDown = (e) => {
    this.#panelsAtPress = e.target instanceof Element && e.target.closest('.p-nav') ? [...document.querySelectorAll(':popover-open')] : null;
  };

  // on the home screen a swipe up from the bottom edge opens the cards. The strip is `.l-edge` of the launcher; the phone's navigation (decision 851) lies over it, so a swipe that starts on it counts too
  #edge = null;

  #edgeDown = (e) => {
    if (!this.#phone || !(e.target instanceof Element) || !(e.target.closest('.l-edge') || (!this.#mode && e.target.closest('.p-nav')))) return;
    this.#edge = { id: e.pointerId, y: e.clientY };
  };

  #edgeUp = (e) => {
    const p = this.#edge;
    if (!p || p.id !== e.pointerId) return;
    this.#edge = null;
    if (p.y - e.clientY > 24) this.#enter('sw-cards');
  };

  #edgeCancel = () => { this.#edge = null; };

  // ---- the windows ----

  get #phone() { return this.#mq.matches; }
  get #mode() { return MODES.find((m) => this.#desk.classList.contains(m)) ?? ''; }

  // the windows, the most recent first; a phone shows only the programs that live in a frame
  #windows() {
    const all = this.#desk.windows().filter((w) => !this.#phone || w.hasAttribute('data-frame'));
    return recentsOrder(all, z);
  }

  #front() { return this.#windows().find((w) => w.classList.contains('focus') && !w.classList.contains('st-min')) ?? this.#windows()[0] ?? null; }

  // ---- the strip (Alt) ----

  #step(dir) {
    if (this.#mode === 'sw-over' || this.#mode === 'sw-cards') { this.#select(this.#pick + dir * (this.#mode === 'sw-cards' ? -1 : 1)); return; }
    if (!this.#open) {
      this.#list = this.#windows();
      if (!this.#list.length) return;
      this.#pick = dir > 0 ? Math.min(1, this.#list.length - 1) : this.#list.length - 1;
      this.#open = true;
      this.#desk.classList.add('sw-strip');
    } else {
      this.#pick = (this.#pick + dir + this.#list.length) % this.#list.length;
    }
    this.#draw();
  }

  #draw() {
    const items = this.#list.map((win, i) => {
      const item = document.createElement('div');
      item.className = 'd-at' + (i === this.#pick ? ' sel' : '') + (win.classList.contains('st-min') ? ' min' : '');
      item.setAttribute('role', 'option');
      item.dataset.i = String(i);
      item.setAttribute('aria-selected', i === this.#pick ? 'true' : 'false');
      const icon = win.querySelector('.d-wbar .ico');
      if (icon) item.append(icon.cloneNode(true));
      const name = document.createElement('span');
      name.textContent = win.getAttribute('aria-label') ?? '';
      item.append(name);
      return item;
    });
    this.#strip.replaceChildren(...items);
  }

  #commit() {
    const win = this.#list[this.#pick];
    this.#close();
    if (win && win.isConnected) this.#desk.raise(win);
  }

  #close() {
    this.#open = false;
    this.#list = [];
    this.#desk.classList.remove('sw-strip');
    this.#strip.replaceChildren();
  }

  #cancel = () => { if (this.#open) this.#close(); };

  // ---- the modes ----

  #enter(mode) {
    this.#close();
    this.#leave();
    document.querySelectorAll('[popover]:popover-open').forEach((p) => { try { p.hidePopover(); } catch { /* gone */ } });
    document.querySelector('b-home')?.edit(false);
    this.#desk.classList.add(mode);
    if (mode === 'sw-app') return;
    this.#pick = Math.max(0, this.#windows().indexOf(this.#front()));
    this.#fit();
    this.#reveal(true);
  }

  #leave() {
    this.#desk.classList.remove(...MODES, 'sw-empty');
    for (const win of this.#desk.windows()) {
      win.classList.remove('sw-sel', 'sw-out', 'sw-drag');
      for (const p of ['order', 'opacity', '--dy']) win.style.removeProperty(p);
    }
    for (const p of ['--cw', '--ch', '--k']) this.#desk.style.removeProperty(p);
  }

  #toggleOverview() {
    if (this.#phone) return;
    if (this.#mode === 'sw-over') this.#leave(); else this.#enter('sw-over');
  }

  // the size of a thumbnail: the whole work area at a scale that lets all windows stand in it (the phone: a card is the whole screen at about 60 %)
  #fit() {
    const mode = this.#mode;
    if (mode !== 'sw-over' && mode !== 'sw-cards') return;
    const list = this.#windows();
    this.#desk.classList.toggle('sw-empty', list.length === 0);
    // the cards stand with the oldest at the left (the newest is at hand); the thumbnails with the newest first
    list.forEach((win) => { win.style.order = String((mode === 'sw-cards' ? 1 : -1) * z(win)); });
    let cw;
    let ch;
    let k;
    if (mode === 'sw-cards') {
      cw = innerWidth;
      ch = innerHeight;
      k = round3(Math.min(0.62, (ch - 190) / ch));
    } else {
      const r = this.#work.getBoundingClientRect();
      cw = r.width;
      ch = r.height;
      k = this.#fitGrid(list.length, cw, ch);
    }
    this.#desk.style.setProperty('--cw', Math.round(cw) + 'px');
    this.#desk.style.setProperty('--ch', Math.round(ch) + 'px');
    this.#desk.style.setProperty('--k', String(k));
    this.#select(this.#pick);
  }

  // the biggest scale at which n windows fit the work area in rows and columns, never bigger than 60 %
  #fitGrid(count, cw, ch) {
    let best = 0.1;
    for (let cols = 1; cols <= Math.max(1, count); cols++) {
      const rows = Math.ceil(Math.max(1, count) / cols);
      const k = Math.min((cw - 2 * PAD.x - (cols - 1) * GAP) / (cols * cw), (ch - PAD.top - PAD.bottom - (rows - 1) * GAP) / (rows * ch));
      if (k > best) best = k;
    }
    return round3(Math.min(0.6, best));
  }

  // the chosen window wears the ring; on a phone it comes to the middle
  #select(i) {
    const list = this.#windows();
    if (!list.length) { this.#pick = 0; return; }
    this.#pick = Math.min(Math.max(i, 0), list.length - 1);
    list.forEach((win, n) => win.classList.toggle('sw-sel', n === this.#pick));
    if (this.#mode === 'sw-cards') this.#reveal(false);
  }

  #reveal(now) {
    const win = this.#windows()[this.#pick];
    if (!win || this.#mode !== 'sw-cards') return;
    const k = parseFloat(this.#desk.style.getPropertyValue('--k')) || 0.6;
    const left = win.offsetLeft + (win.offsetWidth * k) / 2 - this.#work.clientWidth / 2;
    this.#work.scrollTo({ left, behavior: now ? 'instant' : 'smooth' });
  }

  // the cards: the one in the middle is the chosen one, wherever the finger left it
  #scrolled = () => {
    if (this.#mode !== 'sw-cards') return;
    const mid = this.#work.getBoundingClientRect().left + this.#work.clientWidth / 2;
    let best = -1;
    let gap = Infinity;
    this.#windows().forEach((win, i) => {
      const r = win.getBoundingClientRect();
      const d = Math.abs(r.left + r.width / 2 - mid);
      if (d < gap) { gap = d; best = i; }
    });
    if (best < 0 || best === this.#pick) return;
    this.#pick = best;
    this.#windows().forEach((win, i) => win.classList.toggle('sw-sel', i === best));
  };

  // a window is chosen: it comes to the front; a phone then shows it full screen
  #activate(win) {
    this.#desk.raise(win);
    if (this.#phone) this.#enter('sw-app'); else this.#leave();
  }

  #closeCard(win, quick) {
    const done = () => { if (win.isConnected) this.#desk.closeWindow(win); };
    if (quick || still()) { done(); return; }
    win.classList.add('sw-out');
    setTimeout(done, CLOSE_MS);
  }

  // ---- the events ----

  // the width crosses the phone's limit, for example a phone is turned: on the wide side the app is a window of the desk; back on the phone the app in front fills the screen again (it had no size there before), unless the person was on the home screen
  #resized = () => {
    const app = this.#mode === 'sw-app';
    if (this.#mode) this.#leave();
    this.#close();
    const front = this.#front();
    if (!this.#phone) this.#hidden = app ? null : front;
    else if (front && !front.classList.contains('st-min') && front !== this.#hidden) this.#enter('sw-app');
  };

  // a phone that is turned stays a phone (decision 1144): nothing changes but the size of the cards
  #turned = () => this.#fit();

  #keydown = (e) => {
    if (e.key === 'Escape') {
      if (this.#open) { e.preventDefault(); this.#close(); } else if (this.#mode === 'sw-over' || this.#mode === 'sw-cards') { e.preventDefault(); this.#leave(); }
      return;
    }
    // the open strip (K04): Enter picks the chosen window, the arrows move the choice; a press on a tile picks it (below)
    if (this.#open && !e.altKey && !e.ctrlKey && !e.metaKey) {
      if (e.key === 'Enter') { e.preventDefault(); e.stopPropagation(); this.#commit(); return; }
      if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') { e.preventDefault(); this.#step(e.key === 'ArrowRight' ? 1 : -1); return; }
    }
    if (e.altKey && !e.ctrlKey && !e.metaKey && e.code === 'Backquote' && !isTextTarget(e.target)) {
      e.preventDefault();
      e.stopPropagation();
      this.#step(e.shiftKey ? -1 : 1);
      return;
    }
    if (e.altKey && !e.ctrlKey && !e.metaKey && !e.shiftKey && e.code === 'KeyO' && !isTextTarget(e.target)) {
      e.preventDefault();
      this.#toggleOverview();
      return;
    }
    if (this.#mode !== 'sw-over' && this.#mode !== 'sw-cards') return;
    const win = this.#windows()[this.#pick];
    const side = this.#mode === 'sw-cards' ? -1 : 1;      // the cards run the other way: the list is the newest first, the cards the oldest first
    if (e.key === 'ArrowLeft' || e.key === 'ArrowUp') { e.preventDefault(); this.#select(this.#pick - side); } else if (e.key === 'ArrowRight' || e.key === 'ArrowDown') { e.preventDefault(); this.#select(this.#pick + side); } else if (e.key === 'Enter' && win) { e.preventDefault(); this.#activate(win); } else if ((e.key === 'Delete' || e.key === 'Backspace') && win) { e.preventDefault(); this.#closeCard(win, true); }
  };

  // letting go of Alt switches (and keeps the browser's menu bar from taking the key)
  #keyup = (e) => {
    if (e.key === 'Alt' && this.#open) { e.preventDefault(); this.#commit(); }
  };

  #click = (e) => {
    if (this.#open) {
      // a click on a tile of the strip picks that window; a click anywhere else leaves it (K04: the strip never stays stuck)
      const tile = e.target.closest('.d-at');
      e.preventDefault();
      if (tile && tile.dataset.i !== undefined) { this.#pick = Number(tile.dataset.i); this.#commit(); } else this.#close();
      return;
    }
    const control = e.target.closest('[data-switch]');
    if (control) {
      e.preventDefault();
      const what = control.dataset.switch;
      if (what === 'overview') { control.closest('[popover]')?.hidePopover?.(); this.#toggleOverview(); }
      else if (what === 'clear') this.#clearAll();
      else if (what === 'close') { const win = this.#windows()[this.#pick]; if (win) this.#closeCard(win, false); }
      return;
    }
    const mode = this.#mode;
    if (mode !== 'sw-over' && mode !== 'sw-cards') return;
    if (this.#quiet) { this.#quiet = false; return; }
    if (e.target.closest('[data-act]')) return;           // the close button of a thumbnail is the desk's own
    const win = e.target.closest('.d-work > .d-win');
    if (win) { e.preventDefault(); this.#activate(win); } else if (!e.target.closest('.d-dock, .d-switch')) this.#leave();
  };

  // on a phone: the recents button opens the cards instead of its popover, and a program of the launcher opens in a window
  #launcher = (e) => {
    if (!(e.target instanceof Element) || !this.#phone) return;
    const nav = e.target.closest('.p-nav [data-switch]');
    if (nav) {
      e.preventDefault();
      const was = this.#panelsAtPress;
      this.#panelsAtPress = null;
      if (nav.dataset.switch === 'back') { if (!was?.some((p) => !p.matches(':popover-open'))) this.#back(true); } else this.#goHome();
      return;
    }
    if (e.target.closest('button[popovertarget="l-recents"]')) { e.preventDefault(); this.#enter('sw-cards'); return; }
    // a program, or a place of this server (the settings, the store): both open between the two bars, never as a page that loses them
    const link = e.target.closest('.launcher a[href], .d-notices a[href], .d-spot a[href]');
    if (!link || e.defaultPrevented || (link.target && link.target !== '_self' && !link.hasAttribute('data-frame')) || link.closest('.menu') || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
    if (link.hasAttribute('data-frame') ? this.#desk.openLink(link) : !/^[?#]/.test(link.getAttribute('href')) && this.#desk.openPlace(link)) {
      e.preventDefault();
      this.#enter('sw-app');
    }
  };

  // ---- swipes: up on a card closes it ----

  #down = (e) => {
    if (e.pointerType === 'mouse' && e.button !== 0) return;
    const card = this.#mode === 'sw-cards' ? e.target.closest('.d-work > .d-win') : null;
    if (!card) return;
    this.#press = { win: card, id: e.pointerId, x: e.clientX, y: e.clientY, t: e.timeStamp, up: false };
  };

  #move = (e) => {
    const p = this.#press;
    if (!p || p.id !== e.pointerId) return;
    const dx = e.clientX - p.x;
    const dy = e.clientY - p.y;
    if (!p.up && dy < -SLOP && Math.abs(dy) > Math.abs(dx)) p.up = true;
    if (p.up && p.win) {
      p.win.classList.add('sw-drag');
      p.win.style.setProperty('--dy', dy + 'px');
      p.win.style.opacity = String(Math.max(0.3, 1 + dy / innerHeight));
    }
  };

  #up = (e) => {
    const p = this.#press;
    if (!p || p.id !== e.pointerId) return;
    this.#press = null;
    const dy = e.clientY - p.y;
    const speed = Math.abs(dy) / Math.max(1, e.timeStamp - p.t);
    if (p.up) this.#quiet = true;
    setTimeout(() => { this.#quiet = false; }, 120);        // the click that follows a swipe comes at once; a tap after it is a tap
    if (!p.win || !p.up) return;
    const k = parseFloat(this.#desk.style.getPropertyValue('--k')) || 0.6;
    p.win.classList.remove('sw-drag');
    if (-dy > innerHeight * k * 0.22 || speed > 0.6) this.#closeCard(p.win, false);
    else { p.win.style.removeProperty('--dy'); p.win.style.removeProperty('opacity'); }
  };

  #cancelPress = (e) => {
    const p = this.#press;
    if (!p || p.id !== e.pointerId) return;
    this.#press = null;
    if (p.win) { p.win.classList.remove('sw-drag'); p.win.style.removeProperty('--dy'); p.win.style.removeProperty('opacity'); }
  };
}

customElements.define('b-switch', BSwitch);
