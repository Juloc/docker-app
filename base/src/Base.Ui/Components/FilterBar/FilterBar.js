// The filter bar's instant apply (FilterBar.cs; PAGE-01: the bar is a plain GET form that works alone, this script only sends it sooner). With script every change of a filter submits the form at once: a choice,
// each date (picked or cleared), the yes-or-no box, a box of the "several choices" list when its list closes; the search submits when typing pauses (400 ms) and on Enter, and the caret comes back to the search
// after the page has loaded again. The stylesheet shows Apply only without script. The phone's sheet holds the same controls in a form of its own and applies the same way (the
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
// a narrow window: the search is a field of its own that the top bar's magnifier opens; typing there asks nothing until Enter
const narrow = () => matchMedia('(max-width: 899px)').matches;
const sendSearch = (form) => { if (!narrow()) sessionStorage.setItem(KEY, '1'); send(form); };

// The magnifier opens the field and puts the cursor into it INSIDE the press, so a phone's keyboard comes at once; a second press never closes it. The cross closes it again (without script both are links).
let asked = false;
addEventListener('click', (e) => {
  const a = e.target instanceof Element ? e.target.closest('a[href="#list-bar-search"], a.fb-shut') : null;
  if (!a || !narrow() || e.defaultPrevented || e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return;
  const input = document.querySelector('.fb-form .list-bar-search input');
  if (!input) return;
  e.preventDefault();
  if (a.classList.contains('fb-shut')) {
    input.value = '';
    input.blur();
    if (asked && location.hash === '#list-bar-search') history.back(); else location.hash = '';
    asked = false;
    return;
  }
  a.closest('details')?.removeAttribute('open');
  if (location.hash !== '#list-bar-search') { location.hash = 'list-bar-search'; asked = true; }      // :target shows it now, so the focus takes
  input.focus({ preventScroll: true });
  input.setSelectionRange(input.value.length, input.value.length);
}, true);

// Back takes the address's fragment away: the field that was opened by it lets the cursor go, so it closes (the keyboard's first Back only hides the keyboard)
addEventListener('popstate', () => {
  const at = document.activeElement;
  if (narrow() && location.hash !== '#list-bar-search' && at?.matches?.('.fb-form .list-bar-search input') && !at.defaultValue) { at.value = ''; at.blur(); asked = false; }
});

document.addEventListener('input', (e) => {
  const form = searchBar(e.target);
  if (!form || narrow()) return;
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

// The back key brings the kept page as it was left: with the choice that was just made in its fields, over a list and an address that do not have it. The fields take back what the server wrote (the forms say
// autocomplete="off", so a page that is read again is not filled in by the browser either). A plain event on the field only repaints its button: it does not bubble, so nothing is sent.
const written = new Map();
const now = (el) => (el.options ? [...el.options].map((o) => o.selected) : el.type === 'checkbox' ? el.checked : el.value);
onPage(() => {
  written.clear();
  for (const form of document.querySelectorAll(BAR)) for (const el of form.elements) if (el.name) written.set(el, now(el));
});
addEventListener('pageshow', (e) => {
  if (!e.persisted) return;
  for (const [el, was] of written) {
    if (String(now(el)) === String(was)) continue;
    if (el.options) [...el.options].forEach((o, i) => { o.selected = was[i]; });
    else if (el.type === 'checkbox') el.checked = was;
    else el.value = was;
    el.dispatchEvent(new Event('change'));
  }
});

onPage(() => {
  if (!sessionStorage.getItem(KEY)) return;
  sessionStorage.removeItem(KEY);
  const search = document.querySelector('.fb-form .list-bar-search input');
  // autofocus: after a soft page change the browser resets the focus, and takes the element that asks for it
  if (search) { search.autofocus = true; search.focus(); const n = search.value.length; search.setSelectionRange(n, n); }
});
