// Back to the same row (LIST-01): a list that goes on by itself remembers the row the person left from and where it stood, and puts it there again when the person comes back: by the browser's Back, by the page's own back link or
// by a soft page change. A classic script the head waits for: <b-listback> stands at the end of the list's pager, so the place is set before the first paint. Rows that were added in place are asked again by Pager.js first (the list
// stays unseen for that moment), at most as many as the person had on the page. A row that is gone by then (archived, deleted) gives its place to its neighbour, else to the old scroll place. Kept per list in sessionStorage; nothing is sent anywhere.
(() => {
  if (customElements.get('b-listback')) return;
  const KEY = 'base.back:';
  const KEPT_MS = 30 * 60 * 1000;

  // the box of the list a pager goes on with: the day list or the table it stands in, else the list, day list or table right before it (also the only one inside what stands before). Null: the pager stays a link.
  const boxOf = (pager) => {
    const inside = pager.closest('.day-list, .day-fragment, .table-panel');
    if (inside) return inside;
    const before = pager.previousElementSibling;
    if (!before) return null;
    if (before.matches('ul, ol, .list, .day-list, .table-panel')) return before;
    const found = before.querySelectorAll(':scope > ul, :scope > ol, :scope > .table-panel');
    return found.length === 1 ? found[0] : null;
  };

  // the element of that box the rows are added to: the days of a day list, the body of a table (the table itself when it has groups), else the list itself
  const rowsIn = (box) => {
    if (!box) return null;
    if (box.matches('.day-list, .day-fragment')) return box.querySelector(':scope > .day-days');
    if (!box.matches('.table-panel')) return box;
    const table = box.querySelector('table');
    return table?.querySelector(':scope > tbody.t-grp') ? table : table?.tBodies[0] ?? null;
  };

  // the element the rows of a pager are added to, in the page or in a fetched one (there the same place is found by where the box stands among its kind)
  const listOf = (pager, doc) => {
    const into = pager.dataset.into;
    if (into) return doc.getElementById(into);
    // a Part pager of an app keeps the element right before it, whatever it is
    if (!('whole' in pager.dataset) && !pager.closest('.day-list')) return pager.ownerDocument === doc ? pager.previousElementSibling : null;
    const box = boxOf(pager);
    if (!box) return null;
    if (pager.ownerDocument === doc) return rowsIn(box);
    const kind = box.matches('.table-panel') ? '.table-panel' : box.matches('.day-list') ? '.day-list' : box.tagName.toLowerCase() + (box.classList.length ? '.' + CSS.escape(box.classList[0]) : '');
    return rowsIn(doc.querySelectorAll(kind)[[...document.querySelectorAll(kind)].indexOf(box)] ?? null);
  };

  // the rows of a list: the entries of a table (also in groups), else what the list holds
  const rowsOf = (list) => (list.tagName === 'TABLE' ? [...list.querySelectorAll(':scope > tbody > tr.t-row')] : [...list.children].filter((row) => !row.matches('li.split-group')));

  // the nearest area around an element that scrolls up and down by itself; null is the page
  const scrollerOf = (element) => {
    for (let box = element.parentElement; box && box !== document.body && box !== document.documentElement; box = box.parentElement) {
      if (/auto|scroll/.test(getComputedStyle(box).overflowY) && box.scrollHeight > box.clientHeight + 1) return box;
    }
    return null;
  };

  // what names a row: its id, else where its first link leads
  const rowKey = (row) => row.id || row.dataset?.id || row.dataset?.day || row.querySelector?.('[id^="row-"]')?.id || row.querySelector?.('a[href]')?.getAttribute('href') || '';

  const addressOf = (pager) => {
    if (pager.dataset.back) return pager.dataset.back;
    const url = new URL(location.href);
    url.searchParams.delete('page');
    url.searchParams.delete('size');
    return url.pathname + url.search;
  };

  const read = (address) => { try { return JSON.parse(sessionStorage.getItem(KEY + address) ?? 'null'); } catch { return null; } };
  const write = (address, state) => { try { sessionStorage.setItem(KEY + address, JSON.stringify(state)); } catch { /* storage is off: the browser does what it does */ } };
  const forget = (address) => { try { sessionStorage.removeItem(KEY + address); } catch { /* as above */ } };

  const topOf = (box) => (box ? box.getBoundingClientRect().top : 0);

  const remember = (pager, row, list, click) => {
    const box = scrollerOf(list);
    const rows = rowsOf(list), at = rows.indexOf(row);
    const keys = (some) => some.map(rowKey).filter(Boolean);
    write(addressOf(pager), { row: rowKey(row), next: keys(rows.slice(at + 1, at + 11)), prev: keys(rows.slice(Math.max(0, at - 10), at).reverse()), rows: rows.length,
      top: box ? box.scrollTop : scrollY, off: row.getBoundingClientRect().top - topOf(box), from: Number(pager.dataset.lo || pager.dataset.page || 1), at: Date.now(), click });
  };

  // the first row that is still seen
  const firstSeen = (list) => {
    const top = Math.max(topOf(scrollerOf(list)), 0);
    return rowsOf(list).find((row) => row.getBoundingClientRect().bottom > top + 1);
  };

  // the row that takes the old place: the row itself; when it is gone the one that followed it, else the one before it, which then stands above that place. Null: not here (yet)
  const spot = (list, state) => {
    const rows = rowsOf(list);
    const by = new Map(rows.map((row) => [rowKey(row), row]));
    if (by.has(state.row)) return { row: by.get(state.row), off: state.off };
    const next = state.next?.find((key) => by.has(key));
    if (next) return { row: by.get(next), off: state.off };
    const before = by.get(state.prev?.find((key) => by.has(key)));
    // gone for sure when rows stand behind the one before it, or when as many rows are here as the person had
    if (before && (before !== rows[rows.length - 1] || rows.length >= state.rows)) return { row: before, off: state.off - before.offsetHeight };
    return null;
  };

  // puts the row where it stood; false while the rows it needs are not there (the area cannot scroll that far yet). <sure>: no more rows come; without a row the old scroll place is taken
  const place = (list, state, sure) => {
    if (!list) return false;
    const found = spot(list, state);
    const box = scrollerOf(list);
    if (!found) {
      if (sure && state.top != null) { if (box) box.scrollTop = state.top; else scrollTo({ top: state.top, behavior: 'instant' }); }
      return false;
    }
    const by = found.row.getBoundingClientRect().top - topOf(box) - found.off;
    if (box) {
      if (!sure && box.scrollTop + by > box.scrollHeight - box.clientHeight + 1) return false;
      box.scrollTop += by;
    } else {
      if (!sure && scrollY + by > document.documentElement.scrollHeight - innerHeight + 1) return false;
      scrollBy({ top: by, behavior: 'instant' });
    }
    return true;
  };

  window.baseList = { listOf, boxOf, rowsOf, scrollerOf, rowKey, addressOf, firstSeen, remember };

  customElements.define('b-listback', class extends HTMLElement {
    connectedCallback() {
      const pager = this.closest('b-pager');
      if (!pager) return;
      const address = addressOf(pager);
      const state = read(address);
      if (!state?.row || Date.now() - state.at > KEPT_MS) return;
      const type = performance.getEntriesByType('navigation')[0]?.type;
      if (!state.click && type !== 'back_forward' && type !== 'reload') return;
      // a list with page numbers begins at the page the first row in place was on
      if (pager.dataset.page && state.from !== Number(pager.dataset.page)) {
        // not when this page tells something ("Archived. Undo"): another load would take the message away before it is read. The row, or the neighbour that has its place now, is put where it stood when it is on this page
        if (document.querySelector('.toasts .toast')) {
          forget(address);
          const put = () => { const here = listOf(pager, document); if (here && spot(here, state)) place(here, state, true); };
          put();
          if (document.readyState !== 'complete') addEventListener('load', put, { once: true });
          return;
        }
        const url = new URL(location.href);
        if (state.from > 1) url.searchParams.set('page', state.from); else url.searchParams.delete('page');
        write(address, { ...state, click: true });
        location.replace(url);
        return;
      }
      forget(address);
      history.scrollRestoration = 'manual';
      // the element the rows are added to stays; the pager at its end is replaced by every load
      const list = listOf(pager, document);
      const settle = () => {
        const again = () => place(list, state, true);
        again();
        window.navigation?.transition?.finished.then(again, () => {});
        if (document.readyState !== 'complete') addEventListener('load', again, { once: true });
      };
      if (place(list, state, false)) { settle(); return; }
      // the rows come first: the list (only it, not the page around it) stays unseen, never longer than a moment
      const show = () => list?.classList.remove('b-returning');
      list?.classList.add('b-returning');
      setTimeout(show, 4000);
      pager.back = {
        ready: () => place(list, state, false),
        more: () => !!list && rowsOf(list).length < (state.rows ?? Infinity),
        done: () => { settle(); show(); pager.back = null; },
      };
      pager.comeBack?.();          // a soft page change: the pager is already awake
    }
  });

  // the last press was in a split view or in a window over the page: a list with data-keep then keeps its place through whatever load follows
  let beside = false;

  // the row a person leaves from
  document.addEventListener('click', (e) => {
    beside = e.target instanceof Element && !!e.target.closest('.split-view, dialog');
    const link = e.target instanceof Element ? e.target.closest('a[href]') : null;
    if (!link || e.button || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return;
    for (const pager of document.querySelectorAll('b-pager')) {
      const list = listOf(pager, document);
      if (!list?.contains(link)) continue;
      const row = rowsOf(list).find((r) => r.contains(link));
      if (row) remember(pager, row, list, true);
    }
  }, true);

  // leaving by any other way: the browser's Back finds the place again
  addEventListener('pagehide', () => {
    for (const pager of document.querySelectorAll('b-pager')) {
      const list = listOf(pager, document);
      if (!list || read(addressOf(pager))?.click) continue;
      const row = firstSeen(list);
      if (row && (scrollY > 0 || scrollerOf(list))) remember(pager, row, list, beside && 'keep' in pager.dataset);
    }
  });
})();
