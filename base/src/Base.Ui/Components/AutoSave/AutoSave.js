// <form data-autosave="names that need the page again">: a setting saves at once, without a save button (decision 877). Each change posts the form to its own address with the header X-Base-Autosave; the server checks it like any other post
// of the form (same page, permission and form token) and answers a saved one with an empty 204 and X-Base-Saved. Anything else is a failure: the form says so and the old values come back. Light and dark is applied at once. Without
// this script the form posts by its own save button (PAGE-01). Nothing is changed at load.
// A form that also swaps parts of the page (it stands in a <b-swap>, decision 731) is sent by an ordinary submit at each change instead: Swap.js posts it, swaps the parts and keeps the scroll place, so a change that
// changes the page needs no reload, and an answer's toast says what happened.
import { onPage } from './dom.js';

const LIMIT_MS = 15000;

/** Whether the server's answer means "saved": nothing else does (a redirect to the sign-in, a refusal, a page shown again, a network fault). */
export function saved(status, header) { return status === 204 && header === '1'; }

// a form's own body, with its token and these fields, to its own address on this origin, in the background; the page it leads to is not asked for (TickRows.js)
export async function sendForm(form, fields) {
  const url = new URL(form.getAttribute('action') || location.href, location.href);
  if (url.origin !== location.origin) throw new Error('another origin');
  const body = new URLSearchParams(new FormData(form));
  for (const [name, value] of Object.entries(fields)) body.set(name, value);
  const answer = await fetch(url, { method: 'POST', body, credentials: 'same-origin', redirect: 'manual', headers: { 'X-Base-Autosave': '1' }, signal: AbortSignal.timeout(20000) });
  // only the server's own word counts (decision 877): the way to the sign-in and a page that says no are no save
  if (!saved(answer.status, answer.headers.get('X-Base-Saved'))) throw new Error('not saved, status ' + answer.status);
}

/** The values of every control of a form, to put back after a failed save. */
export function remember(form) {
  return [...form.elements].filter((e) => e.name && e.type !== 'submit').map((e) => ({
    e,
    value: e.value,
    checked: e.checked,
    selected: e.options ? [...e.options].map((o) => o.selected) : null,
  }));
}

export function restore(kept) {
  for (const { e, value, checked, selected } of kept) {
    if (e.type === 'checkbox' || e.type === 'radio') e.checked = checked;
    else if (selected) [...e.options].forEach((o, i) => { o.selected = selected[i]; });
    else if (e.type !== 'file') e.value = value;
  }
}

const state = new WeakMap();          // form -> { old: what is stored, busy, again }
let restoring = false;

const of = (form) => {
  let s = state.get(form);
  if (!s) state.set(form, (s = { old: remember(form), busy: false, again: null }));
  return s;
};

// light or dark: the page shows the choice at once, and every switch of the page follows it
function scheme(value) {
  const root = document.documentElement;
  if (value === 'light' || value === 'dark') root.dataset.scheme = value; else delete root.dataset.scheme;
  // the bar over an installed app's window goes with the page (decision 1173): "auto" has both colours in the head again at the next page
  const page = getComputedStyle(document.body).backgroundColor;
  for (const bar of document.querySelectorAll('meta[name=theme-color]')) bar.content = page;
  for (const radio of document.querySelectorAll('form[data-autosave] input[type=radio][name=scheme]')) radio.checked = radio.value === (value || 'auto');
}
const shown = (form) => form.querySelector('input[name=scheme]:checked')?.value ?? null;

// a dialog over the page hears that something is being saved (DialogHost.js): it waits for it before it loads the page again
function save(form, name) {
  const going = store(form, name);
  form.dispatchEvent(new CustomEvent('base:saving', { bubbles: true, detail: going }));
  return going;
}

async function store(form, name) {
  const s = of(form);
  if (s.busy) { s.again = s.again && s.again !== name ? '*' : name; return; }
  s.busy = true;
  const failed = form.querySelector('[data-autosave-failed]');
  const said = form.querySelector('[data-autosave-said]');
  if (failed) failed.hidden = true;
  if (said) said.textContent = '';
  const sent = remember(form);
  let ok = false;
  try {
    const address = new URL(form.getAttribute('action') || location.pathname, location.href);
    if (address.origin === location.origin) {
      const body = new URLSearchParams(new FormData(form));
      const answer = await fetch(address, { method: 'POST', body, credentials: 'same-origin', redirect: 'manual', keepalive: true, headers: { 'X-Base-Autosave': '1' }, signal: AbortSignal.timeout(LIMIT_MS) });
      ok = saved(answer.status, answer.headers.get('X-Base-Saved'));
    }
  } catch { /* the network failed: not saved */ }
  s.busy = false;
  if (ok) {
    s.old = sent;
    if (said) said.textContent = said.dataset.autosaveSaid;
    // the desk hears that the person's look may have changed (decision 1138, Desk.js): the windows of its programs look again
    if (form.getAttribute('action') === '/settings/appearance' && typeof BroadcastChannel !== 'undefined') { const channel = new BroadcastChannel('base.look'); channel.postMessage('look'); channel.close(); }
    const again = s.again;
    s.again = null;
    if (again) { await store(form, again); return; }
    const reload = (form.dataset.autosave || '').split(' ').filter(Boolean);
    if (reload.includes(name) || (name === '*' && reload.length)) location.reload();
    return;
  }
  s.again = null;
  const before = shown(form);
  restoring = true;
  restore(s.old);
  for (const { e } of s.old) if (e.tagName === 'SELECT') e.dispatchEvent(new Event('change', { bubbles: true }));       // a dropdown paints its choice again
  restoring = false;
  if (before !== null) scheme(shown(form));
  if (failed) failed.hidden = false;
}

function start() {
  onPage(() => { for (const form of document.querySelectorAll('form[data-autosave]')) of(form); });      // also the forms a soft page change brings (decision 880)
  // a form that came later (a card in a dialog): what it holds before the first change is what a failed save puts back
  document.addEventListener('focusin', (e) => { const form = e.target?.form; if (form?.hasAttribute('data-autosave')) of(form); });
  document.addEventListener('change', (e) => {
    const form = e.target?.form;
    if (restoring || !form?.hasAttribute('data-autosave') || !e.target.name) return;
    if (form.closest('b-swap')) { form.requestSubmit(); return; }
    if (e.target.name === 'scheme') scheme(e.target.value);
    save(form, e.target.name);
  });
  // Enter in a text field: saved in place instead of posting the page
  document.addEventListener('submit', (e) => {
    if (!e.target.hasAttribute?.('data-autosave') || e.defaultPrevented || e.target.closest('b-swap')) return;
    e.preventDefault();
    save(e.target, '');
  });
}

if (typeof document !== 'undefined') start();
