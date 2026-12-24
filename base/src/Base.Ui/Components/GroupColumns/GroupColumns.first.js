// <b-groupcols>: remembers in this browser which groups of a GroupColumns are folded, per page address, part and group. It stands at the END of the part, so it starts when the groups are there: on a full
// load before the first paint (a classic script the head waits for), and at once when a swap puts the part in again. Nothing is sent anywhere.
(() => {
  if (customElements.get('b-groupcols')) return;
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
