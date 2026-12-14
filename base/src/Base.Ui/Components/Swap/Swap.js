// <b-swap data-parts="a b">: a form that posts in the background and swaps named parts of the page (decision 731, PAGE-01, SEC-04). The server wrote the form so it works without script. With script, a submit of a form
// inside the element (or of the undo button of a toast, which stands outside) posts the SAME body, with the session's token in it, to this origin; the browser follows the redirect; the answer must be a page of this one;
// each part named in data-parts (data-swap="name") that the answer and the page both carry is put in place of the old one, the scroll place and the focus stay, the toast the answer carries is shown, the counts of the menu are
// taken over and the toast is said in a polite live region. A fault before the post is sent: the form is sent as it is. After it (the post is done): the page the post led to is opened, never a second post.
import { partNames, swappable, postable, fallback, replaceTarget, pathTo, nodeAt } from './SwapPlan.js';

const TOAST = '.toasts:not(b-notify)';        // the toast of a redirect (b-notify.toasts is the live region of the notifications)
const PART = (name) => `[data-swap="${name}"]`;
const members = new Set();
let busy = false;
let say = null;

// the menu's counts are not in a part; each link's badge is taken over from the answer, and a count that fell to nothing has no badge there, so the old one goes
function syncBadges(next) {
  for (const link of document.querySelectorAll('nav a[href], .tab[href]')) {
    const fresh = [...next.querySelectorAll('nav a[href], .tab[href]')].find((a) => a.getAttribute('href') === link.getAttribute('href') && a.className === link.className);
    if (!fresh) continue;
    const was = link.querySelector('.nav-badge'), now = fresh.querySelector('.nav-badge');
    if (was && now) was.replaceWith(document.importNode(now, true));
    else if (was) was.remove();
    else if (now) (link.querySelector('.tab-pill') ?? link).append(document.importNode(now, true));
  }
}

// a script of the answer never runs (a part is markup); a node of another document is taken over
const take = (node) => {
  const copy = document.importNode(node, true);
  for (const script of copy.querySelectorAll('script')) script.remove();
  return copy;
};

function announce(text) {
  if (!say) {
    say = document.createElement('div');
    say.className = 'sr-only';
    say.setAttribute('role', 'status');
    say.setAttribute('aria-live', 'polite');
    document.body.append(say);
  }
  say.textContent = '';
  setTimeout(() => { say.textContent = text; }, 60);
}

function showToast(next) {
  document.querySelector(TOAST)?.remove();
  const toast = next.querySelector(TOAST);
  if (!toast) return;
  document.body.append(take(toast));
  announce((toast.querySelector('.toast-text')?.textContent ?? '').trim());
}

// the focus goes back to the same control: by its place in the part, when the node there is the same control (same id, key or form action); else by id, by data-swap-focus, by the action of its form (a row that moved);
// else the swapped part itself gets the focus, so it stays in place
function keepFocus(place, swapped) {
  const ok = (n) => n && typeof n.focus === 'function' && n.tabIndex >= 0;
  const same = (n) => (place.id ? n.id === place.id : place.key ? n.getAttribute?.('data-swap-focus') === place.key : place.action ? n.form?.getAttribute('action') === place.action : true);
  const at = nodeAt(place.copy, place.path);
  let target = ok(at) && same(at) ? at : null;
  const find = (test) => { for (const part of swapped) for (const n of part.querySelectorAll('*')) if (ok(n) && test(n)) return n; return null; };
  if (!target && place.id) target = find((n) => n.id === place.id);
  if (!target && place.key) target = find((n) => n.getAttribute('data-swap-focus') === place.key);
  if (!target && place.action) target = find((n) => n.matches('button:not([type=button]):not([type=reset]), input[type=submit]') && n.form?.getAttribute('action') === place.action);
  if (target) { target.focus({ preventScroll: true }); return; }
  // nothing found: the swapped part holds the focus (a part with display: contents cannot, so its first element does)
  for (const n of [place.copy, place.copy.firstElementChild]) {
    if (!n) continue;
    n.setAttribute('tabindex', '-1');
    n.focus({ preventScroll: true });
    if (document.activeElement === n) return;
  }
}

function swapIn(next, names, form, had) {
  const pairs = [];
  for (const name of names) {
    const fresh = next.querySelector(PART(name)), old = document.querySelector(PART(name));
    if (fresh && old) pairs.push({ fresh, old });
  }
  if (!pairs.length) return false;
  // a sheet around the form is closed before anything is replaced, so a new copy of it never opens again
  form.closest('b-sheet')?.close?.();
  const active = had ?? document.activeElement;           // taken before the button was disabled: a disabled button loses the focus
  let place = null;                                     // the focus is put back at the same place of the same part
  const swapped = [];
  for (const { fresh, old } of pairs) {
    const path = active && active !== document.body ? pathTo(old, active) : null;
    const copy = take(fresh);
    old.replaceWith(copy);
    if (path) place = { copy, path, id: active.id, key: active.getAttribute?.('data-swap-focus'), action: active.form?.getAttribute('action') };
    swapped.push(copy);
  }
  syncBadges(next);
  showToast(next);
  if (place) keepFocus(place, swapped);
  (form.isConnected ? form : swapped[0]).dispatchEvent(new CustomEvent('base-swapped', { bubbles: true }));
  return true;
}

async function post(form, submitter, names) {
  const button = submitter ?? form.querySelector('button[type=submit], button:not([type])');
  let request;
  try {
    request = [new URL(form.getAttribute('action') || '', location.href), { method: 'POST', body: new URLSearchParams(new FormData(form, submitter ?? undefined)), credentials: 'same-origin', headers: { Accept: 'text/html' } }];
  } catch {
    form.submit();                                      // a fault before anything was sent (fallback({ sent: false }))
    return;
  }
  const had = document.activeElement;
  button?.setAttribute('disabled', '');
  let answer;
  try {
    answer = await fetch(...request);
  } catch {
    // the post may have reached the server: never send it again (fallback({ sent: true })), look at the page as it is now
    if (fallback({ sent: true }) === 'reload') location.assign(location.href);
    return;
  }
  try {
    const next = swappable({ type: answer.headers.get('Content-Type') || '', answerUrl: answer.url, pageUrl: location.href })
      ? new DOMParser().parseFromString(await answer.text(), 'text/html') : null;
    const x = scrollX, y = scrollY;
    const target = replaceTarget(answer.url, location.href);
    if (!next || !swapIn(next, names, form, had)) throw new Error('not swapped');
    button?.removeAttribute('disabled');
    // the button kept its place outside the parts: it gets the focus back that disabling took from it
    if (had === button && button?.isConnected && (document.activeElement === document.body || !document.activeElement)) button.focus({ preventScroll: true });
    if (target) history.replaceState(history.state, '', target);
    // the place stays: now, after the layout of the swapped parts, and on the next frames (the toast or an image may lay out later)
    scrollTo(x, y);
    requestAnimationFrame(() => { scrollTo(x, y); requestAnimationFrame(() => scrollTo(x, y)); });
  } catch {
    location.assign(location.href);                     // none of the parts was in the answer: the page as it is now, a get
  }
}

function onSubmit(event, names) {
  const form = event.target;
  if (event.defaultPrevented || !(form instanceof HTMLFormElement) || typeof DOMParser !== 'function' || typeof fetch !== 'function') return;
  if (!postable({ method: form.method, action: form.getAttribute('action') || '', pageUrl: location.href, enctype: form.enctype, hasFile: !!form.querySelector('input[type=file]') })) return;
  event.preventDefault();
  if (busy) return;                                     // a second tap while the first post is on its way does nothing
  busy = true;
  post(form, event.submitter, names).finally(() => { busy = false; });
}

// the undo button of a toast stands outside the element: it swaps the parts of the page too
function onToast(event) {
  if (!(event.target instanceof HTMLFormElement) || !event.target.matches('.toast-form')) return;
  const names = [...new Set([...members].flatMap((m) => partNames(m.dataset.parts)))];
  if (names.length) onSubmit(event, names);
}

class BSwap extends HTMLElement {
  #on = (event) => { if (this.contains(event.target)) onSubmit(event, partNames(this.dataset.parts)); };

  connectedCallback() {
    this.addEventListener('submit', this.#on);
    if (!members.size) document.addEventListener('submit', onToast);
    members.add(this);
  }

  disconnectedCallback() {
    this.removeEventListener('submit', this.#on);
    members.delete(this);
    if (!members.size) document.removeEventListener('submit', onToast);
  }
}

customElements.define('b-swap', BSwap);
