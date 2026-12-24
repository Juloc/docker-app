// <b-hero> stands as the last child of a hero carousel and works on its parent. The server wrote the carousel so it works without script (a scroller that snaps, and links to every slide). This script adds:
// - the arrows go one slide on from the slide shown now, round in a circle, and the movement always goes the way the arrow points, also from the last slide to the first. The slides stay in their place in the page; what changes is only
//   the order in which the scroller lays them out (the style "order"), always together with the scroller's place, so nothing is seen to jump. At rest the slide shown stands in the middle, so a swipe goes round as well;
// - the browser's own snapping is off while the script runs: after a new layout it goes back to the slide it remembers from the layout before. So a finger moves the scroller here (the page still scrolls up and down by itself, touch-action),
//   and what scrolls it otherwise (a wheel, the focus) ends on the nearest slide;
// - only the scroller moves, never the page, smooth unless the person prefers less motion, and the dot of the slide in view is marked (aria-current). The arrow keys on the focused scroller go one slide on or back;
// - with data-seconds the next slide comes after that time, never when the person prefers less motion: a pause button shows, the current dot fills while it waits (the class "playing", which the server already wrote, and the property
//   --hero-interval on the carousel; the script takes the class away to stop it and changes the class "alt" to restart it), and a key on the scroller or the pause button stops it until "resume" is pressed;
// - it turns only while it can be seen: scrolled out of the window or in a hidden tab the clock and the filling stand still, so a page left open lays out and paints nothing, and the time starts anew when it is seen again.
const NEAR = 0.02;            // of a slide: the scroller stands on it
const STILL_MS = 'onscrollend' in window ? 1000 : 140;         // no scrolling for so long: it has come to rest; a browser that says so itself ("scrollend") needs this only as a net
const LATE_MS = 1200;         // a movement of ours that has not moved for so long and has not arrived is put at its end
const DRAG_PX = 8;            // a finger that has gone so far sideways drags
const FAR = 0.25;             // a drag over so much of a slide goes on to the next one ...
const FLICK = 0.35;           // ... and so does a quick one (px per ms)

class BHero extends HTMLElement {
  #off = null;
  #timer = 0;
  #rest = 0;

  connectedCallback() {
    const root = this.parentElement;
    const slides = root?.querySelector('.hero-slides');
    if (!slides || slides.children.length < 2) return;
    this.#off = new AbortController();
    const signal = this.#off.signal;
    const calm = matchMedia('(prefers-reduced-motion: reduce)');
    const dots = [...root.querySelectorAll('.hero-dot')];
    const items = [...slides.children];
    const n = items.length;
    const middle = Math.floor((n - 1) / 2);
    const seconds = Number(this.dataset.seconds) || 0;
    const pause = root.querySelector('.hero-pause');
    const sign = getComputedStyle(slides).direction === 'rtl' ? -1 : 1;

    let order = items.map((_, i) => i);        // which slide stands at which place, from the start side on
    let current = 0;                           // the slide shown, or the one a movement goes to
    let near = true;                           // the carousel is in the window
    let moving = false, paused = false, heading = 0, waiting = 0;
    let finger = null;                         // { id, x, dragging, at, last } while one is down

    const width = () => items[0].getBoundingClientRect().width || 1;
    const place = () => Math.abs(slides.scrollLeft) / width();
    const nearest = () => order[Math.min(n - 1, Math.max(0, Math.round(place())))];
    const scroll = (to, behavior) => slides.scrollTo({ left: sign * to * width(), behavior });
    // the circle laid out from the slide `first` on, the scroller at the place `at`: both at once, so the eye sees no change
    const layOut = (first, at) => {
      order = items.map((_, i) => (first + i + n) % n);
      order.forEach((slide, i) => { items[slide].style.order = i; });
      scroll(at, 'instant');
    };

    const arm = () => {
      clearTimeout(this.#timer);
      if (!seconds || paused || calm.matches || !near || document.hidden) { root.classList.remove('playing'); return; }       // stopped: the current dot is a full bar
      root.style.setProperty('--hero-interval', seconds + 's');
      root.classList.add('playing');
      root.classList.toggle('alt');        // restart the filling by another animation name (never a frame without the fill, as dropping the class was)
      this.#timer = setTimeout(() => { if (finger) arm(); else step(1); }, seconds * 1000);
    };
    const mark = (slide) => {
      current = slide;
      dots.forEach((dot, i) => { if (i === slide) dot.setAttribute('aria-current', 'true'); else dot.removeAttribute('aria-current'); });
      arm();
    };
    const later = (ms) => { clearTimeout(this.#rest); this.#rest = setTimeout(() => settle(ms === LATE_MS), ms); };
    const glide = (goal) => {
      moving = true;
      if (goal !== current) mark(goal);
      scroll(order.indexOf(goal), calm.matches ? 'instant' : 'smooth');
      later(LATE_MS);
    };

    // to the slide `goal` in the direction `way` (1 on, -1 back), from wherever the scroller is now, also in the middle of a movement
    const move = (goal, way) => {
      const at = place();
      const edge = way > 0 ? Math.floor(at + NEAR) : Math.ceil(at - NEAR);
      const from = order[Math.min(n - 1, Math.max(0, edge))];
      if (goal === from) {
        if (way === heading) waiting = way;       // clicked all the way round before it arrived: the step is done as soon as it has
        else { heading = 0; mark(goal); scroll(order.indexOf(goal), 'instant'); later(STILL_MS); }       // called back before it had begun to move
        return;
      }
      if (way > 0) layOut(from, Math.max(0, at - edge)); else layOut(from + 1, n - 1 + Math.min(0, at - edge));
      heading = way;
      glide(goal);
    };
    const step = (way) => { if (!waiting) move((current + way + n) % n, way); };

    // another width (the window, a side panel): the slide shown stays the one shown
    let wide = width();
    const resized = () => {
      if (Math.abs(width() - wide) < 0.5) return false;
      wide = width();
      scroll(order.indexOf(current), 'instant');
      later(STILL_MS);
      return true;
    };

    // the scroller has come to rest: beside a slide it glides on to the nearest one; on a slide, that one goes to the middle of the layout, so there is one on both sides
    const settle = (late) => {
      if (finger?.dragging || resized()) return;
      clearTimeout(this.#rest);
      const goal = moving ? current : nearest();
      if (Math.abs(place() - order.indexOf(goal)) * width() > 1) {        // the last pixels count: touched while it still moves, the scroller would end beside the slide
        if (!moving) { glide(goal); return; }
        if (!late) { later(LATE_MS); return; }
        scroll(order.indexOf(goal), 'instant');
      }
      moving = false;
      if (n > 2 && order[middle] !== goal) layOut(goal - middle, middle);
      if (goal !== current) mark(goal);
      if (waiting) { const way = waiting; waiting = 0; step(way); }
    };

    const on = (target, name, fn, more) => target.addEventListener(name, fn, { signal, ...more });
    on(slides, 'scroll', () => {
      if (finger?.dragging || resized()) return;
      if (moving) { later(LATE_MS); return; }       // on its way: late is counted from the last step it made (a busy machine starts slowly)
      if (nearest() !== current) mark(nearest());       // a wheel, the focus: the dot follows as soon as the next slide has the larger half
      later(STILL_MS);
    }, { passive: true });
    on(slides, 'scrollend', () => settle(false));
    const size = new ResizeObserver(() => resized());
    size.observe(slides);
    const seen = new IntersectionObserver(([entry]) => {
      if (entry.isIntersecting === near) return;
      near = entry.isIntersecting;
      arm();
    });
    if (seconds) { seen.observe(root); on(document, 'visibilitychange', arm); }

    // a finger or a pen: sideways it drags the slides, up and down it scrolls the page (the browser then takes it back with "pointercancel")
    on(slides, 'pointerdown', (e) => { if (e.pointerType !== 'mouse' && e.isPrimary) finger = { id: e.pointerId, x: e.clientX, dragging: false, at: 0, last: [] }; });
    on(slides, 'pointermove', (e) => {
      if (e.pointerId !== finger?.id) return;
      const gone = sign * (finger.x - e.clientX);       // more than 0: on, to the next slide
      if (!finger.dragging) {
        if (Math.abs(gone) < DRAG_PX) return;
        const shown = nearest(), beside = place() - order.indexOf(shown);
        const spot = n > 2 ? middle : gone > 0 ? 0 : 1;        // of two slides the other one goes to the side the finger pulls from
        layOut(shown - spot, spot + beside);
        Object.assign(finger, { dragging: true, x: e.clientX, at: spot + beside, spot });
        moving = false; waiting = 0;
        slides.setPointerCapture(e.pointerId);
        return;
      }
      finger.last = [...finger.last.filter((p) => e.timeStamp - p.t < 100), { t: e.timeStamp, gone }];
      scroll(Math.min(n - 1, Math.max(0, finger.at + gone / width())), 'instant');
    });
    const lift = (e) => {
      if (e.pointerId !== finger?.id) return;
      const { dragging, last, spot } = finger;
      finger = null;
      if (!dragging) return;
      const way = place() - spot, time = last.length > 1 ? last.at(-1).t - last[0].t : 0;
      const speed = time > 0 ? (last.at(-1).gone - last[0].gone) / time : 0;
      const on1 = e.type === 'pointerup' && (Math.abs(way) > FAR || (Math.abs(speed) > FLICK && Math.sign(speed) === Math.sign(way)));
      heading = Math.sign(way);
      glide(order[Math.min(n - 1, Math.max(0, spot + (on1 ? Math.sign(way) : 0)))]);
    };
    for (const name of ['pointerup', 'pointercancel']) on(slides, name, lift);

    const [back, next] = [root.querySelector('.hero-controls > a:first-child'), root.querySelector('.hero-controls > a:last-child')];
    on(root, 'click', (event) => {
      if (event.button || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
      const link = event.target instanceof Element ? event.target.closest('a[href^="#"]') : null;
      if (!link) return;
      const goal = items.findIndex((item) => '#' + item.id === link.getAttribute('href'));
      if (goal < 0 && link !== back && link !== next) return;
      event.preventDefault();
      if (link === back) step(-1);
      else if (link === next) step(1);
      else if (goal !== current) { waiting = 0; move(goal, goal > current ? 1 : -1); }
      else arm();
    });
    on(slides, 'keydown', (event) => {
      if (event.target !== slides || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey || !['ArrowLeft', 'ArrowRight'].includes(event.key)) return;
      event.preventDefault();
      step((event.key === 'ArrowRight' ? 1 : -1) * sign);
    });

    if (seconds && pause && !calm.matches) {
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

    slides.style.scrollSnapType = 'none';
    slides.style.touchAction = 'pan-y pinch-zoom';
    signal.addEventListener('abort', () => { size.disconnect(); seen.disconnect(); slides.style.scrollSnapType = slides.style.touchAction = ''; });
    mark(nearest());        // the first, or the one the address names (#id-2)
    settle(false);
  }

  disconnectedCallback() { clearTimeout(this.#timer); clearTimeout(this.#rest); this.#off?.abort(); this.#off = null; }
}

customElements.define('b-hero', BHero);
