// <b-filter>: what the filter sheet of the base does with script (CODE-06). Without it Apply sends every field, an empty one as "name=" and the "All" choice as "name=", which the page reads as no filter (documented on FilterSheet).
// With it the empty fields and the "All" choice are left out of the address when Apply is pressed: they are disabled while the form is sent and enabled again at once, so a page left by the back button is whole.
// A sectioned sheet (FilterSheet.Sections) gets more: the list of the groups is shown (a tap scrolls the group to the top of the column and the group in view is marked), and a chip pair of a group with Tri becomes ONE chip that a tap
// turns from off to with, to without and back to off (the two check boxes stay the value of the form, so what is sent is what the server wrote the form for).
class BFilter extends HTMLElement {
  #off = [];

  #onSubmit = (e) => {
    const off = [];
    for (const el of e.target.elements) {
      if (!el.name || el.disabled) continue;
      const empty = el.value === '' && (el.type === 'number' || el.type === 'text' || el.type === 'search' || (el.type === 'radio' && el.checked));
      if (empty) { el.disabled = true; off.push(el); }
    }
    setTimeout(() => { for (const el of off) el.disabled = false; }, 0);
  };

  connectedCallback() {
    this.addEventListener('submit', this.#onSubmit);
    this.#off.push(() => this.removeEventListener('submit', this.#onSubmit));
    const nav = this.querySelector('.filter-nav');
    const main = this.querySelector('.filter-main');
    if (nav && main) this.#sections(nav, main);
    this.#tri();
  }

  disconnectedCallback() {
    this.#off.forEach((off) => off());
    this.#off = [];
  }

  #on(target, name, fn, opts) { target.addEventListener(name, fn, opts); this.#off.push(() => target.removeEventListener(name, fn, opts)); }

  #sections(nav, main) {
    const items = [...nav.querySelectorAll('[data-to]')];
    const calm = matchMedia('(prefers-reduced-motion: reduce)');
    const target = (item) => document.getElementById(item.dataset.to);
    const mark = () => {
      if (!main.clientHeight) return;        // hidden: nothing is measured
      const top = main.getBoundingClientRect().top;
      let now = items[0];
      for (const item of items) if (target(item) && target(item).getBoundingClientRect().top - top <= 24) now = item;
      if (main.scrollTop + main.clientHeight >= main.scrollHeight - 2) now = items[items.length - 1];
      if (now.hasAttribute('aria-current')) return;
      for (const item of items) { if (item === now) item.setAttribute('aria-current', 'true'); else item.removeAttribute('aria-current'); }
      if (nav.scrollWidth > nav.clientWidth) nav.scrollTo({ left: now.offsetLeft - (nav.clientWidth - now.offsetWidth) / 2 });        // a phone: the list is one row, the marked group stays in sight
    };
    for (const item of items) {
      this.#on(item, 'click', () => {
        const to = target(item);
        if (to) main.scrollTo({ top: to.offsetTop, behavior: calm.matches ? 'auto' : 'smooth' });
      });
    }
    this.#on(main, 'scroll', mark, { passive: true });
    const watch = new ResizeObserver(mark);        // the sheet is hidden until its address is the target: the places are known only when it shows
    watch.observe(main);
    this.#off.push(() => watch.disconnect());
    mark();
  }

  #tri() {
    this.#on(this, 'click', (e) => {
      const label = e.target instanceof Element ? e.target.closest('.chip-pair > .chip:not(.chip-not)') : null;
      if (!label) return;
      const pair = label.parentElement;
      const withBox = label.querySelector('input');
      const notBox = pair.querySelector('.chip-not input');
      if (!withBox || !notBox) return;
      e.preventDefault();
      if (withBox.checked) { withBox.checked = false; notBox.checked = true; }
      else if (notBox.checked) notBox.checked = false;
      else withBox.checked = true;
    });
  }
}

customElements.define('b-filter', BFilter);
