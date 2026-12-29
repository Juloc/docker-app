// Back means back (decision 1061): X, Cancel, the head's Back, Save and Delete lead to the place the person came from, with its filters and its scroll place. The browser knows the history of each tab and frame itself (the
// Navigation API); this module walks it backwards. Without that API, and without script, every address stays the one the page wrote.
// The place before is the newest entry that is another page (the same path with another filter does not count), was no form that has been sent, sends nothing by itself (b-autostart) and is no step of a window
// without an address of its own (Step.js, decision 1067).
// The arrow before the heading on a computer (BackArrow) is one of those links. In a window of a desk (Kit/dock.js) the page says whether it can go back ({can}) and goes back when the desk asks; once the desk says it draws
// the arrow itself, the page's own is taken out (remembered for the session). No address is ever in such a message.
// base sends no referrer, so the browser hides the address of an earlier document: each entry keeps its own in its state ({u, y, posted, auto, step}).
// A page that has a way of its own inside one address (the folders of an explorer) says so after each step, from DOMContentLoaded on: document.dispatchEvent(new CustomEvent('base:way', { detail: { up, inside } })). `up` is the address
// one level up (null: at the top), `inside(at)` says whether the view on screen is further in than `at`, the address of this page the person came to first. Inside, the arrow leads up; else to the place they came from, and up only when
// there is none. A press for up asks the page first ('base:up', cancelable), so it can take the step in place; the address is followed when it does not.
// A link with data-back goes to that very entry. A form posts up to five such places in _back; the server takes the first when the post finished something (PageHost, BackPlaces).
import './NewVersion.js';      // every page of the frame notices a new version of the server (decision 1146)
import { onPage } from './dom.js';
import { leaveOr } from './LeaveGuard.js';
import { leftOpen } from './Step.js';        // Back closes the window over the page first (decision 1067): on every page of the frame

const MOST = 5, ROOM = 3500, FIELD = '_back', SENT = 'base.sent', FAILED = 'base.failed', FRESH = 30000;

export const pathOf = (at) => String(at ?? '').split(/[?#]/)[0];

/** The places before the entry at `index`, newest first, at most `most`, each path once; entries are {at, posted, auto, step}, `at` the path and query. */
export function walk(entries, index, most = MOST) {
  const found = [], seen = new Set([pathOf(entries[index]?.at)]);
  for (let i = index - 1; i >= 0 && found.length < most; i--) {
    const one = entries[i];
    if (!one?.at || one.posted || one.auto || one.step || seen.has(pathOf(one.at))) continue;
    seen.add(pathOf(one.at));
    found.push(one);
  }
  return found;
}

/** The address of the page on screen the person came to first: the oldest entry of the same path after the place before (`from` its position, -1 without one). */
export const cameTo = (entries, index, from) => entries.slice(from + 1, index + 1).find((one) => one.at && pathOf(one.at) === pathOf(entries[index]?.at))?.at ?? null;

/** The lines of the field: the places, for a button of a page (`own` false) the page itself first; "" when there is nothing to say. */
export function lines(here, found, own) {
  const all = (own ? found : [{ at: here }, ...found.filter((one) => pathOf(one.at) !== pathOf(here))]).slice(0, MOST);
  let text = '';
  for (const { at } of all) {
    const next = text ? text + '\n' + at : at;
    if (next.length > ROOM) break;
    text = next;
  }
  return text;
}

/** Brings the page to the place it was left at; a long list needs its next rows first (b-pager), and the person's own scrolling ends it. */
export function stand(y) {
  let stop = false;
  const end = () => { stop = true; };
  for (const name of ['wheel', 'touchstart', 'keydown', 'pointerdown']) addEventListener(name, end, { once: true, passive: true });
  const until = Date.now() + 6000;
  const step = () => {
    if (stop) return;
    scrollTo({ top: y, behavior: 'instant' });
    if (Math.abs(scrollY - y) > 2 && Date.now() < until && document.querySelector('b-pager')) setTimeout(step, 120);
  };
  step();
}

const nav = () => globalThis.navigation;
const address = () => location.pathname + location.search;
const sendsItself = () => !!document.querySelector('b-autostart');
const framed = () => !!document.querySelector('.shell-main');      // only a page of the frame: a door has a small form of its own
const kept = (entry) => { const s = entry?.getState?.(); return (s && typeof s === 'object' && s.baseBack) || {}; };
const local = (url) => { if (!url) return null; const u = new URL(url); return u.origin === location.origin ? u.pathname + u.search : null; };
const history_ = () => (nav()?.entries() ?? []).map((entry) => { const s = kept(entry); return { key: entry.key, at: s.u ?? local(entry.url), y: s.y ?? 0, posted: !!s.posted, auto: !!s.auto, step: !!s.step }; });
/** The places before the page on screen, newest first (see {@link walk}). */
export const before = () => walk(history_(), nav()?.currentEntry?.index ?? -1);
const read = (key) => { try { return JSON.parse(sessionStorage.getItem(key) ?? 'null'); } catch { return null; } };
const write = (key, value) => { try { if (value === null) sessionStorage.removeItem(key); else sessionStorage.setItem(key, JSON.stringify(value)); } catch { /* storage is off: the scroll place is not restored */ } };

// writes into the state of the current entry, keeping whatever else is there
function keep(change) {
  const entry = nav()?.currentEntry;
  if (!entry) return;
  const state = entry.getState();
  if (state !== undefined && state !== null && typeof state !== 'object') return;      // another script's own value: left alone
  const was = state?.baseBack ?? {}, now = { ...was, u: address(), ...change };
  if (history.state?.baseBare || was.step) now.step = !!history.state?.baseBare;      // a window's step without an address of its own (Step.js)
  if (Object.keys(now).some((k) => now[k] !== was[k])) nav().updateCurrentEntry({ state: { ...state, baseBack: now } });
}

const leave = () => keep({ y: Math.round(scrollY) });

/** Notes that this page is being left by a post, so the page that follows can stand where its older entry did. */
export function sent() {
  write(SENT, { key: nav()?.currentEntry?.key, at: address(), y: Math.round(scrollY), t: Date.now() });
}

/**
 * Adds the field to the data of a post of `form` (or takes it away); true when the form is the page's own (the page is then a step that was sent). A form of a dialog over the page, one of a notification and one
 * that brings its own _back say nothing.
 */
export function placesFor(form, submitter) {
  if (!nav()?.currentEntry || !framed()) return null;
  if ((submitter?.getAttribute('formmethod') || form.getAttribute('method') || 'get').toLowerCase() !== 'post') return null;
  const target = submitter?.getAttribute('formtarget') || form.getAttribute('target');
  if (target && target !== '_self') return null;
  const action = new URL((submitter?.hasAttribute('formaction') ? submitter.getAttribute('formaction') : form.getAttribute('action')) || location.href, location.href);
  if (action.origin !== location.origin) return null;
  if (form.querySelector('input[name="_notice"], input[name="' + FIELD + '"]:not([data-base-back])')) return null;
  const card = form.closest('dialog.sheet');
  if (card && (card.matches(':modal') || card.previousElementSibling?.matches('.sheet-scrim'))) return null;
  const own = action.pathname === location.pathname || !!card?.matches('.as-page') || form.hasAttribute('data-own-form');
  // a page that sends by itself (b-autostart) is no place to come back to, not even from its own button: it would send again, and again
  return { own, text: lines(address(), before(), own || sendsItself()) };
}

function onSubmit(event) {
  const form = event.target;
  if (event.defaultPrevented || !(form instanceof HTMLFormElement)) return;
  form.querySelector('input[data-base-back]')?.remove();
  const places = placesFor(form, event.submitter);
  if (!places) return;
  if (places.text) {
    const field = document.createElement('input');
    field.type = 'hidden';
    field.name = FIELD;
    field.value = places.text;
    field.setAttribute('data-base-back', '');
    form.append(field);
  }
  sent();
  keep({ y: Math.round(scrollY), ...(places.own ? { posted: true } : {}), auto: sendsItself() });
}

// the page's own way (base:way), null on every other page
let way = null;
function wayUp() {
  if (!way?.up) return null;
  const to = before()[0];
  if (!to) return way.up;
  const all = history_(), first = cameTo(all, nav().currentEntry.index, all.findIndex((one) => one.key === to.key));
  return first && way.inside(first) ? way.up : null;
}

function onWay(event) {
  const { up, inside } = event.detail ?? {};
  way = { up: typeof up === 'string' && new URL(up, location.href).origin === location.origin ? up : null, inside: typeof inside === 'function' ? inside : () => false };
  aim();
  tellDesk();
}

// the links of the page that lead back: the head's Back, the cross and Cancel of a card that is the page (the cross is marked by the server, Cancel is the link of the foot to the same address)
function aim() {
  if ((!nav() && !way) || document.querySelector('b-back')) return;
  for (const card of document.querySelectorAll('dialog.sheet.as-page')) {
    const cross = card.querySelector('.sheet-head a[data-back]');
    if (cross) for (const a of card.querySelectorAll('.sheet-foot a[href]')) if (a.href === cross.href && !a.hasAttribute('data-dialog')) a.setAttribute('data-back', '');
  }
  const to = before()[0], up = wayUp();
  for (const a of document.querySelectorAll('a[data-back]')) {
    a.dataset.written ??= a.getAttribute('href') ?? '';
    const at = up && a.matches('.head-arrow') ? up : to && goesBack(a.dataset.written) ? to.at : a.dataset.written;
    if (at) { a.setAttribute('href', at); a.removeAttribute('aria-disabled'); }
    else { a.removeAttribute('href'); a.setAttribute('aria-disabled', 'true'); }      // only the arrow is ever without both
  }
  document.documentElement.classList.toggle('can-back', !!to || !!up);
}

// a way back to another view of this very page is that view, not the place before
const goesBack = (written) => !written || new URL(written, location.href).pathname !== location.pathname;

function onClick(event) {
  const a = event.target instanceof Element ? event.target.closest('a[data-back]') : null;
  if (!a || event.defaultPrevented || event.button || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
  const media = a.matches('.head-arrow') && document.querySelector('b-back a[href]');      // a details page of media leads back its own way (MediaBack.js)
  if (media) { event.preventDefault(); media.click(); return; }
  if (a.target || a.hasAttribute('data-dialog') || a.closest('b-back') || a.closest('dialog:modal')) return;
  const up = a.matches('.head-arrow') ? wayUp() : null;
  if (up) {
    if (!document.dispatchEvent(new CustomEvent('base:up', { cancelable: true, detail: { up } }))) event.preventDefault();
    return;
  }
  if (!nav()) return;
  const to = before()[0], written = a.dataset.written ?? a.getAttribute('href') ?? '';
  if (!to || !goesBack(written)) return;
  event.preventDefault();
  nav().traverseTo(to.key).committed.catch(() => { if (written) location.assign(written); });
}

// ---- a window of a desk (Kit/dock.js) ----

const bare = (path) => path.replace(/\/+$/, '');
/** Whether a written way back is somewhere to go: not the path of the own desk (`desk`, null outside its windows), which is the desk itself and no page of the window (decision 1065). */
export const leadsBack = (written, base, desk) => !!written && (desk === null || bare(new URL(written, base).pathname) !== bare(desk));
// the path of the desk around this window, when the window belongs to this app's own desk (decision 507); a desk of another origin cannot be read, and there "/" is this app's own start
function ownDesk() {
  try { return document.querySelector('.shell.in-desk') ? window.parent.document.querySelector('b-desk')?.dataset.deskPath ?? null : null; } catch { return null; }
}
/** Whether a written way back is only the list of the settings that stands beside the page already (`list`: the addresses in that list): its address shows the first of them again. An area of the list is a place of its own. */
export function besideAlready(written, base, list) {
  const path = (at) => bare(new URL(at, base).pathname), to = written ? path(written) : '';
  return !!to && list.some((at) => path(at).startsWith(to + '/')) && !list.some((at) => path(at) === to);
}
const listBeside = () => [...document.querySelectorAll('nav.nav-settings a[href]')].filter((a) => a.checkVisibility?.() ?? a.offsetParent).map((a) => a.getAttribute('href'));
const wayOut = (a) => {
  const written = a.dataset.written ?? a.getAttribute('href');
  // a link to the very page on screen (the cross of a card that is closed) leads nowhere
  return leadsBack(written, location.href, ownDesk()) && new URL(written, location.href).href !== location.href && !besideAlready(written, location.href, listBeside());
};

/** Whether there is somewhere to go back to: an earlier page, or a way back the page wrote. */
const canBack = () => before().length > 0 || !!wayUp() || [...document.querySelectorAll('a[data-back]')].some(wayOut) || (inPhoneShell() && (!!nav()?.canGoBack || !!history.state?.baseStep));
// the phone shell's frame (the name is PhoneBack.js's): its Back key asks the page instead of the history (decision 1135), so a window over the page and a page the history alone leads back to count too
const inPhoneShell = () => window.name === 'b-phone-shell';
let told = null;
const tellDesk = () => { told = canBack(); globalThis.baseDesk?.back?.(told); };

// the desk's arrow is pressed: what the person would press in the page, so an edit still asks before it is left; a dialog that is open closes first
function deskBack() {
  if (inPhoneShell() && history.state?.baseStep) { history.back(); return; }      // a window over the page closes first (Step.js)
  const open = document.querySelector('dialog:modal .sheet-head a[href]');
  const link = open ?? [...document.querySelectorAll('a.head-arrow[href], a[data-back][href]')].find((a) => before().length > 0 || (a.matches('.head-arrow') && wayUp()) || wayOut(a));
  // on the phone, up to a place the history does not know (after a reload of the desk) replaces the page: else the next Back would lead down again (decision 1135)
  if (link && inPhoneShell() && !open && link.matches('a[data-back]') && !link.hasAttribute('data-dialog') && !before().length && !wayUp() && !document.querySelector('b-back')) leaveOr(document, () => location.replace(link.href));
  else if (link) link.click();
  else if (before()[0]) nav().traverseTo(before()[0].key);
  else if (inPhoneShell() && nav()?.canGoBack) history.back();
}

let barHeard = false;
function deskBarShown() {
  barHeard = true;
  document.documentElement.classList.add('desk-back');
  write('base.backbar', 1);
}

function desk() {
  const api = globalThis.baseDesk;
  if (!api?.back) return;
  api.on('back', deskBack);
  api.on('backbar', deskBarShown);
  // a desk of before is remembered for the tab (Arrow.first.js); one that does not say it again draws no arrow, and the page takes its own back (decision 1074)
  if (document.documentElement.classList.contains('desk-back')) setTimeout(() => {
    if (barHeard) return;
    document.documentElement.classList.remove('desk-back');
    write('base.backbar', null);
  }, 1000);
  addEventListener('resize', () => { if (canBack() !== told) tellDesk(); });      // a narrow window hides the list beside the page
}

// this page came up: a form that was sent is stepped over by the browser's own back, and the page after a post stands where its older entry did
function arrive(restored) {
  const entry = nav()?.currentEntry;
  if (!entry) return;
  const way = nav().activation, loaded = performance.getEntriesByType('navigation')[0];
  const post = read(SENT);
  write(SENT, null);
  if (!restored && loaded?.responseStatus >= 400) { if (post) write(FAILED, post.key); return; }      // the form came back with its errors
  const traversed = restored || (way ? way.navigationType === 'traverse' : loaded?.type === 'back_forward');
  if (traversed) {
    if (leftOpen()) stand(kept(entry).y ?? 0);
    if (!kept(entry).posted || read(FAILED) === entry.key) return;
    const onward = way?.from && way.from.index >= 0 && way.from.index < entry.index;
    if (onward && nav().canGoForward) nav().forward();
    else if (nav().canGoBack) nav().back();
    return;
  }
  if (!post || Date.now() - post.t > FRESH || location.hash || loaded?.type === 'reload') return;
  const at = address(), older = history_().slice(0, entry.index).findLast((one) => one.at === at && !one.posted && !one.step);
  const y = older ? older.y : post.at === at ? post.y : 0;
  if (y > 0) stand(y);
}

function start() {
  const api = nav();
  document.addEventListener('base:way', onWay);
  document.addEventListener('click', onClick);
  if (!api) { desk(); globalThis.baseDesk?.back?.([...document.querySelectorAll('a[data-back][href]')].some(wayOut)); return; }
  desk();
  onPage(() => { way = null; keep({ auto: sendsItself() }); aim(); tellDesk(); });      // also after a soft page change (decision 880)
  arrive(false);
  addEventListener('pageshow', (event) => { if (event.persisted) { arrive(true); aim(); tellDesk(); } });
  api.addEventListener('currententrychange', () => { keep({}); tellDesk(); });
  addEventListener('pagehide', leave);
  addEventListener('scrollend', leave, { passive: true });
  document.addEventListener('click', leave, true);
  addEventListener('submit', onSubmit);
}

if (typeof document !== 'undefined') start();
