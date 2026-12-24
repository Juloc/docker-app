// <b-groupcols>: remembers in this browser which groups of a GroupColumns are folded, per page address, part and group. It stands at the END of the part, so it starts when the groups are there: on a full
// load before the first paint (a classic script the head waits for), and at once when a swap puts the part in again. Nothing is sent anywhere. With GroupColumns.Fill it also keeps how far each group is scrolled.
(() => {
  if (customElements.get('b-groupcols')) return;
  // where the reader is in groups that scroll for themselves (GroupColumns.Fill): kept when a swap writes the part again, and in this tab for a reload or a way back
  const places = new Map();
  const arrival = performance.getEntriesByType('navigation')[0]?.type;
  const scrollers = (box) => [['', box.querySelector(':scope > .gcols')], ...[...box.querySelectorAll('[data-gc]')].map((g) => [g.dataset.gc, g.querySelector('.gc-list')])];
  customElements.define('b-groupcols', class extends HTMLElement {
    connectedCallback() {
      const box = this.parentElement;
      if (!box) return;
      const key = 'base.fold:' + location.pathname + ':' + (this.dataset.key || '');
      const read = () => { try { return JSON.parse(localStorage.getItem(key)) || {}; } catch { return {}; } };
      const chosen = read();
      for (const group of box.querySelectorAll('[data-gc]')) {
        const open = chosen[group.dataset.gc], fold = group.querySelector('details');
        if (fold && typeof open === 'boolean') fold.open = open;
      }
      if (box.classList.contains('fill')) {
        const at = 'base.place:' + location.pathname + location.search + ':' + (this.dataset.key || '');
        let was = places.get(at);
        if (!was && (arrival === 'reload' || arrival === 'back_forward')) { try { was = JSON.parse(sessionStorage.getItem(at)); } catch { /* none */ } }
        for (const [name, el] of scrollers(box)) if (el && was?.[name]) { if (name) el.scrollTop = was[name]; else el.scrollLeft = was[name]; }
        box.addEventListener('scroll', () => {
          const now = {};
          for (const [name, el] of scrollers(box)) { const n = el && (name ? el.scrollTop : el.scrollLeft); if (n) now[name] = Math.round(n); }
          places.set(at, now);
          try { sessionStorage.setItem(at, JSON.stringify(now)); } catch { /* no storage: it starts at the top */ }
        }, { capture: true, passive: true });
      }
      if (box.dataset.gcKept) return;
      box.dataset.gcKept = '1';
      // the press on a head (also by the keyboard), before the browser folds: what it will be is the choice. The toggle event is not used: an open details fires it by itself.
      box.addEventListener('click', (e) => {
        const head = e.target.closest('summary.gc-head');
        if (!head || e.defaultPrevented) return;
        const fold = head.parentElement, next = read();
        next[fold.parentElement.dataset.gc] = !fold.open;
        try { localStorage.setItem(key, JSON.stringify(next)); } catch { /* no storage: the groups just fold */ }
      });
    }
  });
})();
