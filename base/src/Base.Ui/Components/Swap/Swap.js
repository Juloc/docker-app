// <b-swap data-parts="a b">: a form that posts in the background and swaps named parts of the page (decision 731, PAGE-01, SEC-04). The server wrote the form so it works without script. With script, a submit of a form
// inside the element (or of the undo button of a toast, which stands outside) posts the SAME body, with the session's token in it, to this origin; the browser follows the redirect; the answer must be a page of this one;
// each part named in data-parts (data-swap="name") that the answer and the page both carry is put in place of the old one, the scroll place and the focus stay, the toast the answer carries is shown, the counts of the menu are
// taken over and the toast is said in a polite live region. A fault before the post is sent: the form is sent as it is. After it (the post is done): the page the post led to is opened, never a second post.
import { styled, announce, inert, fragment, PART_ASK } from './dom.js';
import { partNames, swappable, postable, fallback, replaceTarget, ledTo, pathTo, nodeAt } from './SwapPlan.js';

const TOAST = '.toasts:not(b-notify)';        // the toast of a redirect (b-notify.toasts is the live region of the notifications)
const PART = (name) => `[data-swap="${name}"]`;
const members = new Set();
let busy = false;
let left = false;                               // a part went away (data-swap-gone): its undo needs the whole page

// the menu's counts are not in a part; each link's badge is taken over from the answer, and a count that fell to nothing has no badge there, so the old one goes
export function syncBadges(next) {
  for (const link of document.querySelectorAll('nav a[href], .tab[href]')) {
    const fresh = [...next.querySelectorAll('nav a[href], .tab[href]')].find((a) => a.getAttribute('href') === link.getAttribute('href') && a.className === link.className);
    if (fresh) putBadge(link, fresh.querySelector('.nav-badge'));
  }
  // which badges the page gave itself belongs to the answer too: the live counts leave those alone (decision 1040)
  const here = document.querySelector('b-notify'), there = next.querySelector('b-notify');
  if (here && there) {
    if (there.dataset.ownBadges) here.dataset.ownBadges = there.dataset.ownBadges;
    else delete here.dataset.ownBadges;
  }
}

// the badges of the menu from the base's part (decision 1040, Notify.js): one element per place this person may open, empty when it has none. A link shows the badge of where it leads, unless an element inside it names another (data-badge-of, empty for none); the link to the administration has none;
// a place the answer does not name stays as it is, and so does one whose badge the page gave itself (`own`: PageBody.Badge wins)
export function syncMenuBadges(next, own) {
  const fresh = new Map([...next.querySelectorAll('[data-place]')].map((place) => [place.dataset.place, place.querySelector('.nav-badge')]));
  for (const link of document.querySelectorAll('nav a[data-nav]:not(.nav-admin)')) {
    const key = link.querySelector('[data-badge-of]')?.dataset.badgeOf ?? link.dataset.nav;
    if (fresh.has(key) && !own.has(key.replace(/^head:/, ''))) putBadge(link, fresh.get(key));
  }
  // on a phone the administration and the settings are lines of the profile's menu, and their sum stands on the picture that opens it
  for (const sum of next.querySelectorAll('[data-alarm]')) {
    if (sum.dataset.of.split(' ').some((place) => own.has(place))) continue;
    // the picture has no mark of its own: it shows the sum only where the menu has those lines
    const name = sum.dataset.alarm;
    const targets = name !== 'both' ? `[data-alarm="${name}"]` : document.querySelector('a[data-alarm]') ? '[data-profile="avatar"]' : null;
    if (targets) for (const target of document.querySelectorAll(targets)) putBadge(target, sum.querySelector('.nav-badge'));
  }
}

// one link's badge: the same stays untouched, none takes the old one away, a new one stands where the frame writes it (in the pill of a tab, before the arrow of an area)
function putBadge(link, now) {
  const was = link.querySelector('.nav-badge');
  if (!now) { was?.remove(); return; }
  if (was?.isEqualNode(now)) return;
  const badge = document.importNode(now, true);
  if (was) was.replaceWith(badge);
  else if (link.classList.contains('nav-area')) link.insertBefore(badge, link.lastElementChild);
  else (link.querySelector('.tab-pill') ?? link).append(badge);
}

const HERE = (address) => { const url = new URL(address, location.href); return url.origin === location.origin ? url : null; };
const get = async (url, headers) => {
  const answer = await fetch(url, { credentials: 'same-origin', headers: { Accept: 'text/html', ...headers }, redirect: 'error', signal: AbortSignal.timeout(20000) });
  if (!answer.ok) throw new Error('status ' + answer.status);
  await styled(answer);
  return answer.text();
};

// one part of this server as a fragment (TriPane.js, SumBar.js); null for an address of another origin
export async function askPart(address) {
  const url = HERE(address);
  return url ? fragment(await get(url, PART_ASK)) : null;
}

// a page of this server, read, never run (SumBar.js takes its named parts)
export async function askPage(address) {
  const url = HERE(address);
  return url ? new DOMParser().parseFromString(await get(url, {}), 'text/html') : null;
}

// a script of the answer never runs (a part is markup); a node of another document is taken over
const take = (node) => {
  return inert(document.importNode(node, true));
};

export function showToast(next) {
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

export function swapIn(next, names, form, had, toast = true, own = false) {      // also JobKey.js (decision 995)
  const pairs = [], gone = [];
  for (const name of names) {
    const fresh = next.querySelector(PART(name)), old = document.querySelector(PART(name));
    if (fresh && old) pairs.push({ fresh, old });
    else if (old && own && old.hasAttribute('data-swap-gone')) gone.push(old);      // the page no longer shows it (a title taken off the list): it leaves here too
  }
  if (!pairs.length && !gone.length) return false;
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
  for (const old of gone) { old.remove(); left = true; }
  syncBadges(next);
  if (toast) showToast(next);
  if (place) keepFocus(place, swapped);
  (form.isConnected ? form : swapped[0] ?? document).dispatchEvent(new CustomEvent('base-swapped', { bubbles: true }));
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
    await styled(answer);
    const next = swappable({ type: answer.headers.get('Content-Type') || '', answerUrl: answer.url, pageUrl: location.href })
      ? new DOMParser().parseFromString(await answer.text(), 'text/html') : null;
    const x = scrollX, y = scrollY;
    const target = replaceTarget(answer.url, location.href);
    if (!next || !swapIn(next, names, form, had, true, answer.ok && new URL(answer.url).pathname === location.pathname)) throw new Error('not swapped');
    button?.removeAttribute('disabled');
    // the button kept its place outside the parts: it gets the focus back that disabling took from it
    if (had === button && button?.isConnected && (document.activeElement === document.body || !document.activeElement)) button.focus({ preventScroll: true });
    if (target) history.replaceState(history.state, '', target);
    // the place stays: now, after the layout of the swapped parts, and on the next frames (the toast or an image may lay out later)
    scrollTo(x, y);
    requestAnimationFrame(() => { scrollTo(x, y); requestAnimationFrame(() => scrollTo(x, y)); });
  } catch {
    // none of the parts was in the answer: the page the post led to when that is another page of this server ("from the start" opens the player), else the page as it is now, a get
    location.assign(ledTo({ redirected: answer.redirected, ok: answer.ok, answerUrl: answer.url, pageUrl: location.href }) ?? location.href);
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
  if (left || !(event.target instanceof HTMLFormElement) || !event.target.matches('.toast-form')) return;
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

// a window over the page saved something and the page named its parts (DialogHost.js, SwapPart.AfterDialog)
// A named part the new page does not have any more (and that did not say it may go, data-swap-gone) is a page that changed more than its parts: nothing is swapped, the page loads.
document.addEventListener('base:swap-parts', (event) => {
  const { next, names } = event.detail;
  const whole = names.every((name) => next.querySelector(PART(name)) || document.querySelector(PART(name))?.hasAttribute('data-swap-gone'));
  event.detail.ok = whole && swapIn(next, names, document.body, null, true, true);
});

customElements.define('b-swap', BSwap);
