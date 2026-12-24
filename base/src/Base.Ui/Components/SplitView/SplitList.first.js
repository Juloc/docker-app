// SplitList: the left side of a SplitView stands where it was (a click on a row loads a whole page), and Up and Down move between its rows. A classic script the head waits for, not a module: the element <b-splitlist> stands after the rows, so the place is set
// before the first paint. It writes no part of the page. The place is kept per list address in sessionStorage.
(() => {
  if (customElements.get('b-splitlist')) return;
  const KEY = 'base.split:';
  const read = (address) => { try { return Number(sessionStorage.getItem(KEY + address)) || 0; } catch { return 0; } };
  const write = (address, top) => { try { sessionStorage.setItem(KEY + address, String(Math.round(top))); } catch { /* storage is off: the anchor stays */ } };

  customElements.define('b-splitlist', class extends HTMLElement {
    connectedCallback() {
      const box = this.closest('.split-scroll');
      if (!box || !box.clientHeight) return;     // a narrow screen does not display the list
      box.scrollTop = read(this.dataset.list);
      const row = box.querySelector('.split-list [aria-current]')?.closest('li');
      if (!row) return;
      const at = row.getBoundingClientRect().top - box.getBoundingClientRect().top + box.scrollTop;
      if (at < box.scrollTop || at + row.offsetHeight > box.scrollTop + box.clientHeight) box.scrollTop = at - (box.clientHeight - row.offsetHeight) / 2;
      // the browser may scroll to the anchor of the address after this: with this margin that lands at the very same place
      row.style.scrollMarginTop = (at - box.scrollTop) + 'px';
    }
  });

  addEventListener('pagehide', () => {
    for (const mark of document.querySelectorAll('b-splitlist')) {
      const box = mark.closest('.split-scroll');
      if (box && box.clientHeight) write(mark.dataset.list, box.scrollTop);
    }
  });

  document.addEventListener('keydown', (e) => {
    if ((e.key !== 'ArrowUp' && e.key !== 'ArrowDown') || e.defaultPrevented || e.altKey || e.ctrlKey || e.metaKey || e.shiftKey) return;
    const row = e.target instanceof Element ? e.target.closest('.split-list a.row') : null;
    if (!row) return;
    const rows = [...row.closest('.split-list').querySelectorAll('a.row')];
    e.preventDefault();
    rows[rows.indexOf(row) + (e.key === 'ArrowDown' ? 1 : -1)]?.focus();
  });
})();
