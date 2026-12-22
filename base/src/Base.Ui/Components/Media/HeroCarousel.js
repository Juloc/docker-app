// <b-hero> stands as the last child of a hero carousel and works on its parent. The server wrote the carousel so it works without script (a scroller that snaps, and links to every slide). This script only adds:
// the links scroll the scroller itself (the page keeps its place, the address does not change), smooth unless the person prefers less motion, and the dot of the slide in view is marked (aria-current).
// The arrow keys on the focused scroller are the browser's own. With data-seconds the next slide comes after that time, never when the person prefers less motion: a pause button shows, the current dot fills while it
// waits (the class "playing", which the server already wrote, and the property --hero-interval on the carousel; the script takes the class away to stop it and changes the class "alt" to restart it), and a key on the scroller or the pause button stops it until "resume" is pressed (a click on a dot only starts the wait again).
class BHero extends HTMLElement {
  #off = [];
  #timer = 0;

  connectedCallback() {
    const root = this.parentElement;
    const slides = root?.querySelector('.hero-slides');
    if (!slides) return;
    const calm = matchMedia('(prefers-reduced-motion: reduce)');
    const dots = [...root.querySelectorAll('.hero-dot')];
    const items = [...slides.children];
    const seconds = Number(this.dataset.seconds) || 0;
    const pause = root.querySelector('.hero-pause');
    let current = 0;
    let paused = false;
    const on = (target, name, fn, opts) => { target.addEventListener(name, fn, opts); this.#off.push(() => target.removeEventListener(name, fn, opts)); };
    // only the scroller moves, never the page (scrollIntoView also scrolled a page read further down back up to the hero at every change)
    const go = (slide) => slides.scrollBy({ left: slide.getBoundingClientRect().left - slides.getBoundingClientRect().left, behavior: calm.matches ? 'auto' : 'smooth' });
    const arm = () => {
      clearTimeout(this.#timer);
      if (!seconds || paused || calm.matches || items.length < 2) { root.classList.remove('playing'); return; }       // stopped: the current dot is a full bar
      root.style.setProperty('--hero-interval', seconds + 's');
      root.classList.add('playing');
      root.classList.toggle('alt');        // restart the filling by another animation name (never a frame without the fill, as dropping the class was)
      this.#timer = setTimeout(() => go(items[(current + 1) % items.length]), seconds * 1000);
    };
    const mark = (i) => { current = i; dots.forEach((dot, k) => { if (k === i) dot.setAttribute('aria-current', 'true'); else dot.removeAttribute('aria-current'); }); arm(); };
    on(root, 'click', (event) => {
      if (event.button || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
      const target = event.target instanceof Element ? event.target : null;
      const link = target?.closest('a[href^="#"]');
      const slide = link && root.contains(link) ? slides.querySelector(`[id="${CSS.escape(link.getAttribute('href').slice(1))}"]`) : null;
      if (!slide) return;
      event.preventDefault();
      go(slide);
    });
    if (seconds && pause && !calm.matches) {
      pause.hidden = false;
      on(pause, 'click', () => {
        paused = !paused;
        pause.setAttribute('aria-pressed', String(paused));
        pause.setAttribute('aria-label', paused ? pause.dataset.resume : pause.dataset.pause);
        const use = pause.querySelector('use');
        if (use) use.setAttribute('href', use.getAttribute('href').replace(/#.*$/, paused ? '#play' : '#pause'));
        arm();
      });
      on(slides, 'keydown', () => { if (!paused) pause.click(); }, { once: true });
    }
    mark(0);
    if (!('IntersectionObserver' in window)) return;
    const seen = new IntersectionObserver((entries) => {
      for (const e of entries) if (e.isIntersecting) mark(items.indexOf(e.target));
    }, { root: slides, threshold: 0.6 });
    items.forEach((item) => seen.observe(item));
    this.#off.push(() => seen.disconnect());
  }

  disconnectedCallback() { clearTimeout(this.#timer); this.#off.forEach((off) => off()); this.#off = []; }
}

customElements.define('b-hero', BHero);
