// The filter bar's instant apply (FilterBar.cs; PAGE-01: the bar is a plain GET form that works alone, this script only sends it sooner). With script every change of a filter submits the form at once: a choice,
// each date (picked or cleared), the yes-or-no box, a box of the "several choices" list when its list closes; the search submits when typing pauses (400 ms) and on Enter, and the caret comes back to the search
// after the page has loaded again. The Apply button is hidden (data-auto on the form); without script it stays. The phone's sheet holds the same controls in a form of its own and applies the same way (the
// page loads again, so the sheet is closed afterwards).
import { onPage } from './dom.js';

const PAUSE = 400;
const KEY = 'fb-search-focus';

const send = (form) => { if (form.isConnected) form.requestSubmit(); };

// Delegated listeners, once for the page: a bar that comes into the page later (a live region, a swap, a dialog) works the same, and no form is wired twice.
const BAR = '.fb-form, .fb-stack';
const states = new WeakMap();
const stateOf = (form) => {
  let state = states.get(form);
  if (!state) states.set(form, state = { timer: 0, pending: new Set() });
  return state;
};
const searchBar = (t) => (t.matches?.('.list-bar-search input') ? t.closest(BAR) : null);
const sendSearch = (form) => { sessionStorage.setItem(KEY, '1'); send(form); };

document.addEventListener('input', (e) => {
  const form = searchBar(e.target);
  if (!form) return;
  const state = stateOf(form);
  clearTimeout(state.timer);
  state.timer = setTimeout(() => sendSearch(form), PAUSE);
});

document.addEventListener('keydown', (e) => {
  const form = e.key === 'Enter' ? searchBar(e.target) : null;
  if (!form) return;
  e.preventDefault();
  clearTimeout(stateOf(form).timer);
  sendSearch(form);
});

// a several-choices list stays open while boxes are ticked: it applies when the list closes (the dropdown removes its "open" class)
const closing = new MutationObserver((records) => {
  for (const r of records) {
    const dd = r.target;
    const form = dd.closest(BAR);
    if (form && !dd.classList.contains('open') && stateOf(form).pending.delete(dd)) send(form);
  }
});

document.addEventListener('change', (e) => {
  const t = e.target;
  const form = t.closest?.(BAR);
  if (!form || searchBar(t)) return;
  const dd = t.closest('b-dropdown');
  if (dd && t.multiple) { stateOf(form).pending.add(dd); closing.observe(dd, { attributes: true, attributeFilter: ['class'] }); return; }
  send(form);
});

// data-auto hides the Apply button; a bar that arrives later gets it too
const mark = () => { for (const form of document.querySelectorAll('.fb-form:not([data-auto]), .fb-stack:not([data-auto])')) form.dataset.auto = ''; };
new MutationObserver(mark).observe(document.documentElement, { childList: true, subtree: true });

onPage(() => {
  mark();
  if (!sessionStorage.getItem(KEY)) return;
  sessionStorage.removeItem(KEY);
  const search = document.querySelector('.fb-form .list-bar-search input');
  // autofocus: after a soft page change the browser resets the focus, and takes the element that asks for it
  if (search) { search.autofocus = true; search.focus(); const n = search.value.length; search.setSelectionRange(n, n); }
});
