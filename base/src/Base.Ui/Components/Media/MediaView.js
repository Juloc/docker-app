// <b-viewsize> stands round the size slider of the list bar's view panel and the "Apply" button under it. Without this script the button sends the bar's form and the server keeps the size in the cookie. With it the slider acts live:
// one property (--media-size) on the element that holds the rows, at most once per frame, that every card and row reads, so nothing is loaded again and what is loaded later has the size too; the card or row at the top of the view stays where it is. On release the size goes into the
// cookie, so the server writes it into the first byte of the next page, and to the app's address when it gave one (data-action), which may keep it with the account. The address and the links then no longer need a size: one in them would
// win over the cookie, so it is taken out. A slider of the episodes (data-of="episodes") moves the tiles of the episode grids in the same way, through a property of its own (--episode-size).
// While the slider is held only the size moves: the arrows of the rows are measured (MediaRow.js, the event b-sized) and further titles are read (a pager that is not drawn asks for nothing) when it is let go.
const YEAR = 365 * 24 * 60 * 60;

const TITLES = { list: '.media-row', title: '.media-list > li, .media-items > li', size: '--media-size' };
const EPISODES = { list: '.episode-wrap.sized', title: '.episode-grid > li', size: '--episode-size' };

// the first card or row that can be seen, and where it stands
function topOfView(kind) {
  const seen = (el) => { const r = el.getBoundingClientRect(); return r.bottom > 0 && r.top < innerHeight && r.right > 0 && r.left < innerWidth ? r : null; };
  for (const row of document.querySelectorAll(kind.list)) {        // the row first, then the places in it: the inside of a row that is not seen is never measured (content-visibility)
    if (!seen(row)) continue;
    for (const el of row.querySelectorAll(kind.title)) { const r = seen(el); if (r) return { el, top: r.top }; }
  }
  return null;
}

// the one element that holds every row of the page: the size is set there, not on the whole document
function commonParent(rows) {
  let el = rows[0]?.parentElement ?? document.documentElement;
  while (el.parentElement && !rows.every((row) => el.contains(row))) el = el.parentElement;
  return el;
}

// what scrolls the element up and down: the nearest box of its own, else the window (a sideways row of cards is not one)
function scroller(el) {
  for (let p = el.parentElement; p && p !== document.body; p = p.parentElement) {
    if (!p.classList.contains('swipe') && p.scrollHeight > p.clientHeight && /auto|scroll/.test(getComputedStyle(p).overflowY)) return p;
  }
  return window;
}

// the address without a size in its query, relative as the page writes it; null when it had none
function without(address, names) {
  const url = new URL(address, location.href);
  if (url.origin !== location.origin || url.pathname !== location.pathname || !names.some((n) => url.searchParams.has(n))) return null;
  for (const n of names) url.searchParams.delete(n);
  return url.pathname + url.search + url.hash;
}

function clearAddresses(names) {
  const here = without(location.href, names);
  if (here) history.replaceState(history.state, '', here);
  for (const link of document.querySelectorAll('a[href]')) {
    const href = link.getAttribute('href');
    const plain = href.startsWith('#') ? null : without(href, names);
    if (plain) link.setAttribute('href', plain);
    const part = link.dataset.part && without(link.dataset.part, names);
    if (part) link.dataset.part = part;
  }
  for (const field of document.querySelectorAll('input[type="hidden"]')) if (names.includes(field.name)) field.remove();
}

class BViewSize extends HTMLElement {
  #off = null;
  #hold = null;   // the title at the top of the view while the slider moves
  #name = '';
  #frame = 0;
  #parent = null;

  connectedCallback() {
    const input = this.querySelector('input[type="range"]');
    if (!input) return;
    this.#off = new AbortController();
    const signal = this.#off.signal;
    const kind = this.dataset.of === 'episodes' ? EPISODES : TITLES;
    this.#name = input.name;
    input.removeAttribute('name');       // the cookie carries the size: a search sent by the bar needs none in its address
    for (const b of this.querySelectorAll('[type="submit"]')) b.hidden = true;

    const resize = () => {
      if (this.#frame) cancelAnimationFrame(this.#frame);
      this.#frame = 0;
      if (!this.#hold) {        // the first move: what is measured is measured before anything is written
        const rows = [...document.querySelectorAll(kind.list)], parent = commonParent(rows);
        this.#hold = topOfView(kind) ?? {};
        if (this.#parent && this.#parent !== parent) this.#parent.style.removeProperty(kind.size);
        this.#parent = parent;
        for (const row of rows) row.classList.add('sized');       // a row in its own columns takes the size from the first move on
      }
      this.#parent.style.setProperty(kind.size, input.value);
      const { el, top } = this.#hold;
      if (!el) return;
      const moved = el.getBoundingClientRect().top - top;
      if (moved) scroller(el).scrollBy({ top: moved, behavior: 'instant' });
    };
    const release = () => {
      resize();
      this.#hold = null;
      document.cookie = `${this.dataset.cookie}=${input.value}; Path=/; Max-Age=${YEAR}; SameSite=Lax${location.protocol === 'https:' ? '; Secure' : ''}`;
      clearAddresses([this.#name, this.dataset.old].filter(Boolean));
      const wide = [];
      for (const img of document.querySelectorAll(':is(.media-card, .media-item) img[srcset]')) {        // a larger cover takes the larger file; measured first, then written, and only what is drawn (a lazy picture is measured by the browser when it comes near)
        if (img.checkVisibility?.({ contentVisibilityAuto: true }) !== false) wide.push([img, img.clientWidth]);
      }
      for (const [img, w] of wide) if (w) img.sizes = Math.ceil(w) + 'px';
      const { action, tokenName, token } = this.dataset;
      if (action && token) fetch(action, { method: 'POST', body: new URLSearchParams({ [tokenName]: token, [this.#name]: input.value }), redirect: 'manual', credentials: 'same-origin', keepalive: true }).catch(() => {});
    };
    const hold = (on) => {
      if (this.hasAttribute('data-held') === on) return;
      this.toggleAttribute('data-held', on);
      for (const pager of document.querySelectorAll('b-pager')) pager.hidden = on;
      if (!on) dispatchEvent(new Event('b-sized'));
    };
    input.addEventListener('pointerdown', () => hold(true), { signal });
    for (const type of ['pointerup', 'pointercancel', 'blur']) addEventListener(type, () => hold(false), { signal });
    input.addEventListener('input', () => { if (!this.#frame) this.#frame = requestAnimationFrame(resize); }, { signal });
    input.addEventListener('change', release, { signal });
  }

  disconnectedCallback() {
    this.#off?.abort();
    cancelAnimationFrame(this.#frame);
    this.#frame = 0;
    this.#off = this.#hold = null;
    const input = this.querySelector('input[type="range"]');
    if (input && this.#name) input.name = this.#name;
    for (const b of this.querySelectorAll('[type="submit"]')) b.hidden = false;
  }
}

customElements.define('b-viewsize', BViewSize);
