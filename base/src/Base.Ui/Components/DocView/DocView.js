// <b-doc>: what a document of pages (DocView) does with script (CODE-06). The markup is already a page: stacked pictures with ids, anchors for the outline and the thumbnails. This adds zoom (steps of fit width,
// 50 to 400 %, ctrl+wheel, pinch, the keys + - 0), the current page that follows the scroll, previous/next, PageUp/PageDown, and Escape for the full form. It sends nothing; nothing moves on load.
const STEPS = [50, 67, 80, 100, 125, 150, 200, 300, 400];
const MIN = 50, MAX = 400;
const clamp = (v) => Math.min(MAX, Math.max(MIN, Math.round(v)));
const reduced = () => matchMedia('(prefers-reduced-motion: reduce)').matches;

class BDoc extends HTMLElement {
  #off = [];
  #zoom = 100;
  #current = 1;
  #frame = 0;

  connectedCallback() {
    this.#box = this.querySelector('.dv-pages');
    this.#root = this.querySelector('.dv');
    if (!this.#box || !this.#root) return;
    this.#imgs = [...this.#box.querySelectorAll('.dv-img')];
    this.#full = this.#root.classList.contains('dv-full');
    for (const img of this.#imgs) img.style.setProperty('--dv-w', (Number(img.getAttribute('width')) || 0) + 'px');
    this.#current = Number(this.querySelector('.dv-thumbs a.on')?.dataset.page) || 1;
    const on = (target, name, fn, options) => { target.addEventListener(name, fn, options); this.#off.push(() => target.removeEventListener(name, fn, options)); };
    on(this, 'click', (e) => this.#click(e));
    on(this, 'keydown', (e) => this.#key(e));
    on(this.#box, 'scroll', () => this.#later(), { passive: true });
    on(window, 'scroll', () => this.#later(), { passive: true });
    on(this.#box, 'wheel', (e) => this.#wheel(e), { passive: false });
    on(this.#box, 'touchstart', (e) => this.#touchStart(e), { passive: true });
    on(this.#box, 'touchmove', (e) => this.#touchMove(e), { passive: false });
    if (this.#full) on(document, 'keydown', (e) => this.#escape(e));
    this.setAttribute('ready', '');
    if (this.#full && !this.#root.classList.contains('held')) this.#box.focus({ preventScroll: true });
  }

  disconnectedCallback() {
    for (const off of this.#off) off();
    this.#off = [];
    cancelAnimationFrame(this.#frame);
  }

  #box; #root; #imgs = []; #full = false; #pinch = null;

  // ---- zoom ----
  #setZoom(value, keep = true) {
    const next = clamp(value);
    if (next === this.#zoom) return;
    const box = this.#box;
    const fy = (box.scrollTop + box.clientHeight / 2) / (box.scrollHeight || 1), fx = (box.scrollLeft + box.clientWidth / 2) / (box.scrollWidth || 1);
    this.#zoom = next;
    this.#root.style.setProperty('--dv-z', String(next));
    if (keep) {
      box.scrollTop = fy * box.scrollHeight - box.clientHeight / 2;
      box.scrollLeft = fx * box.scrollWidth - box.clientWidth / 2;
    }
    const text = this.#full && next === 100 ? this.dataset.fit : (this.dataset.percent || '{n} %').replace('{n}', String(next));
    for (const el of this.querySelectorAll('.dv-zoom')) el.textContent = text;
  }

  #step(direction) {
    if (direction > 0) this.#setZoom(STEPS.find((s) => s > this.#zoom) ?? MAX);
    else this.#setZoom([...STEPS].reverse().find((s) => s < this.#zoom) ?? MIN);
  }

  #wheel(e) {
    if (!e.ctrlKey) return;      // a pinch on a trackpad arrives as ctrl+wheel too
    e.preventDefault();
    this.#setZoom(this.#zoom * Math.exp(-e.deltaY * 0.01));
  }

  #touchStart(e) {
    this.#pinch = e.touches.length === 2 ? { d: this.#dist(e.touches), z: this.#zoom } : null;
  }

  #touchMove(e) {
    if (!this.#pinch || e.touches.length !== 2) return;
    e.preventDefault();
    this.#setZoom(this.#pinch.z * this.#dist(e.touches) / this.#pinch.d);
  }

  #dist(touches) { return Math.hypot(touches[0].clientX - touches[1].clientX, touches[0].clientY - touches[1].clientY) || 1; }

  // ---- pages ----
  #later() {
    if (this.#frame) return;
    this.#frame = requestAnimationFrame(() => { this.#frame = 0; this.#follow(); });
  }

  // the current page is the last one whose top is above a line a third into the visible part of the box
  #follow() {
    const rect = this.#box.getBoundingClientRect();
    const top = Math.max(rect.top, 0), bottom = Math.min(rect.bottom, innerHeight);
    if (bottom <= top) return;
    const line = top + (bottom - top) * 0.33;
    let page = 1;
    this.#imgs.forEach((img, i) => { if (img.getBoundingClientRect().top <= line) page = i + 1; });
    this.#show(page);
  }

  #show(page) {
    if (page === this.#current) return;
    this.#current = page;
    const text = (this.dataset.of || '').replace('{n}', String(page)).replace('{m}', String(this.#imgs.length));
    for (const el of this.querySelectorAll('.dv-page')) el.textContent = text;
    for (const a of this.querySelectorAll('.dv-thumbs a')) { const on = Number(a.dataset.page) === page; a.classList.toggle('on', on); if (on) a.setAttribute('aria-current', 'page'); else a.removeAttribute('aria-current'); }
    for (const group of [this.querySelector('.dv-side'), this.querySelector('.dv-sheet-outline')]) {
      if (!group) continue;
      const links = [...group.querySelectorAll('.dv-o')];
      let at = -1;
      links.forEach((a, i) => { if (Number(a.dataset.page) <= page) at = i; });
      links.forEach((a, i) => { a.classList.toggle('on', i === at); if (i === at) a.setAttribute('aria-current', 'location'); else a.removeAttribute('aria-current'); });
    }
    this.querySelector('.dv-thumbs a.on')?.scrollIntoView({ block: 'nearest' });
  }

  #go(page) {
    const img = this.#imgs[Math.min(this.#imgs.length, Math.max(1, page)) - 1];
    if (!img) return;
    const box = this.#box;
    const behavior = reduced() ? 'auto' : 'smooth';
    if (box.scrollHeight > box.clientHeight + 1) box.scrollTo({ top: box.scrollTop + img.getBoundingClientRect().top - box.getBoundingClientRect().top - parseFloat(getComputedStyle(box).paddingTop || '0'), behavior });
    else scrollTo({ top: scrollY + img.getBoundingClientRect().top - 8, behavior });
  }

  // ---- input ----
  #click(e) {
    const button = e.target instanceof Element ? e.target.closest('button[data-act]') : null;
    if (button) {
      const act = button.dataset.act;
      if (act === 'in') this.#step(1); else if (act === 'out') this.#step(-1);
      else if (act === 'prev') this.#go(this.#current - 1); else if (act === 'next') this.#go(this.#current + 1);
      return;
    }
    const link = e.target instanceof Element ? e.target.closest('a[data-page]') : null;
    if (!link || e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
    if (link.closest('b-sheet')) return;      // in the sheet the plain address closes it (BottomSheet.js) and shows the page
    e.preventDefault();
    this.#go(Number(link.dataset.page));
  }

  #key(e) {
    if (e.defaultPrevented || e.ctrlKey || e.metaKey || e.altKey) return;
    const t = e.target instanceof Element ? e.target : null;
    if (t?.closest('input, textarea, select, [contenteditable]')) return;
    if (e.key === '+' || e.key === '=') this.#step(1);
    else if (e.key === '-') this.#step(-1);
    else if (e.key === '0') this.#setZoom(100);
    else if ((e.key === 'PageDown' || e.key === 'PageUp') && (t === this.#box || t === document.body)) this.#go(this.#current + (e.key === 'PageDown' ? 1 : -1));
    else return;
    e.preventDefault();
  }

  #escape(e) {
    if (e.key !== 'Escape' || e.defaultPrevented || this.#root.classList.contains('held')) return;
    if (location.hash === '#' + this.#root.id + '-outline' || document.querySelector('.dialog[open]')) return;
    this.querySelector('.dv-fhead a[href]')?.click();
  }
}

customElements.define('b-doc', BDoc);
