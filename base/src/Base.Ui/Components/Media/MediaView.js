// <b-viewsize> stands round the size slider of the list bar's view panel and the "Apply" button under it. Without this script the button sends the bar's form. With it the slider acts at once on the whole page and nothing is
// loaded again, so the button is hidden: while the slider moves every MediaRow and MediaItemList of the page takes the class of the step (the card or row at the top of the view stays where it is), and when it is released the
// step is written into the address, into the page's own links that carry the list on (the same path: href and data-part) and into the hidden size fields of forms, so the next page and the next loaded titles keep it.
const LISTS = '.media-row, .media-item-list';

// the first card or row that can be seen, and where it stands
function topOfView() {
  for (const el of document.querySelectorAll('.media-card, .media-item')) {
    const r = el.getBoundingClientRect();
    if (r.bottom > 0 && r.top < innerHeight && r.right > 0 && r.left < innerWidth) return { el, top: r.top };
  }
  return null;
}

// what scrolls the element up and down: the nearest box of its own, else the window (a sideways row of cards is not one)
function scroller(el) {
  for (let p = el.parentElement; p && p !== document.body; p = p.parentElement) {
    if (!p.classList.contains('swipe') && p.scrollHeight > p.clientHeight && /auto|scroll/.test(getComputedStyle(p).overflowY)) return p;
  }
  return window;
}

// the address with the step in its query, relative as the page writes it
function withSize(address, name, size) {
  const url = new URL(address, location.href);
  url.searchParams.set(name, size);
  return url.pathname + url.search + url.hash;
}

function carry(name, size) {
  history.replaceState(history.state, '', withSize(location.href, name, size));
  for (const link of document.querySelectorAll('a[href]')) {
    const href = link.getAttribute('href');
    if (href.startsWith('#')) continue;
    const url = new URL(href, location.href);
    if (url.origin !== location.origin || url.pathname !== location.pathname) continue;
    link.setAttribute('href', withSize(href, name, size));
    if (link.dataset.part) link.dataset.part = withSize(link.dataset.part, name, size);
  }
  for (const field of document.querySelectorAll('input[type="hidden"]')) if (field.name === name) field.value = size;
}

class BViewSize extends HTMLElement {
  #off = [];
  #hold = null;   // the title at the top of the view while the slider moves

  connectedCallback() {
    const input = this.querySelector('input[type="range"]');
    if (!input) return;
    for (const b of this.querySelectorAll('[type="submit"]')) b.hidden = true;
    const steps = Array.from({ length: Number(input.max) }, (_, i) => 'media-size-' + (i + 1));
    const resize = () => {
      this.#hold ??= topOfView();
      for (const list of document.querySelectorAll(LISTS)) {
        list.classList.remove(...steps);
        list.classList.add('sized', 'media-size-' + input.value);
      }
      if (!this.#hold) return;
      const { el, top } = this.#hold;
      const moved = el.getBoundingClientRect().top - top;
      if (moved) scroller(el).scrollBy({ top: moved, behavior: 'instant' });
    };
    const release = () => {
      resize();
      this.#hold = null;
      carry(input.name, input.value);
    };
    input.addEventListener('input', resize);
    input.addEventListener('change', release);
    this.#off.push(() => { input.removeEventListener('input', resize); input.removeEventListener('change', release); });
  }

  disconnectedCallback() {
    this.#off.forEach((off) => off());
    this.#off = [];
    this.#hold = null;
    for (const b of this.querySelectorAll('[type="submit"]')) b.hidden = false;
  }
}

customElements.define('b-viewsize', BViewSize);
