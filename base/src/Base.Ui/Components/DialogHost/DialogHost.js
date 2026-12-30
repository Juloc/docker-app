// The dialog over the page (decision 483, pattern P3): a link or button marked data-dialog (LinkButton.Dialog, MenuItem.Link(dialog: true), a selection form) opens the card of its address as a modal <dialog> over the
// page the person is on; so does every ordinary link of this site to a page that is a dialog card (dialog-pages.js, decision 1090), and one whose answer has no card is followed the ordinary way. The address is fetched, only from this origin (DialogUrl.js), and only the card (dialog.sheet.as-page) is taken from the answer, but the "Really?" card (decision 762: it holds form#really-form and stands after the page's own card) when the answer has one. The form of the card posts as it always did (by fetch, with the
// session's token it carries); on success the page underneath loads again in place (or, when it is gone because the thing it showed was deleted, the person goes where the server's redirect says) and the toast of the redirect
// shows there; a card that comes back (a mistake in a field, the next step) replaces the content of the dialog, and closing it after that loads the page again. Without this script the address is a page of the shell (PAGE-01). A card that is already a page (the address typed or reloaded)
// posts the same way and replaces its history entry, so Back never returns to a form that was saved (A32). Focus goes into the dialog and back to what opened it.
// A card brings no script tags of its own: the answer names the modules of its parts (a date field, a when-row, a fold-row) in X-Base-Scripts, and styled() loads them before the card is shown (decision 1085).
// Back closes the dialog first (Step.js, decision 1067): it has one entry of the history while it is open, and a link that leaves from inside it takes that entry's place.
import { dialogUrl, isDialogPage } from './DialogUrl.js';
import pages from './dialog-pages.js';
import { styled, onPage, inert, methodOf } from './dom.js';
import { placesFor, sent, before } from './Return.js';   // back means back (decision 1061)
import { leaveOr, leaves } from './LeaveGuard.js';        // an edit in the dialog asks before it is closed unsaved
import { opened } from './Step.js';

const ASK = { 'X-Base': '1', 'X-Base-Dialog': '1' };
let host = null;
let opener = null;
let step = null;          // the entry of the history of the dialog over the page (Step.js)
let under = null;         // a second entry while the card shown was asked from another card (DialogCard.CrossGoesBack): Back leads to that card first
// the cross of such a card: the way back to the card it was asked from
const wayBack = (el) => el?.querySelector('.sheet-head a[data-dialog][href]');
const forget = () => { under?.done(); under = null; };
// a post of the dialog over the page was answered with a card (a secret shown once, the next step, a mistake in a field): the post may have changed what the page shows, so closing the dialog
// afterwards (the cross, Done, Cancel, Escape) loads the page under it again, or goes where the closing link points when that page is gone
let posted = false;
let leaveTo = null;
let saving = null;        // a field of the card that saves itself (AutoSave.js) and is still on its way

const send = async (url, init) => {
  const r = await fetch(url, { credentials: 'same-origin', ...init, headers: { ...ASK, ...(init && init.headers) } });
  const to = r.headers.get('X-Base-Location');
  if (r.status === 204 && to) return { to };
  if (!(r.headers.get('content-type') || '').includes('text/html')) return {};
  await styled(r);        // the stylesheets and modules of the card's parts come first: it is never shown without its look or with a dead button
  const doc = new DOMParser().parseFromString(await r.text(), 'text/html');
  const cards = doc.querySelectorAll('dialog.sheet.as-page');
  const card = doc.querySelector('dialog.sheet:has(form#really-form)') || cards[cards.length - 1];
  if (card) return { card };
  // a 4xx page without a card (a refusal, an expired form): its own words, not only "something went wrong" (2.0.1)
  const say = r.status >= 400 && r.status < 500 ? alertText(doc) : '';
  return say ? { say } : {};
};

// the words of an error page: its [role=alert] (title and line), else its hint text; plain text only
const alertText = (doc) => {
  const el = doc.querySelector('[role=alert]') || doc.querySelector('.hint, .auth-line');
  return el ? (el.textContent || '').replace(/\s+/g, ' ').trim().slice(0, 300) : '';
};

// shows those words at the top of the dialog that is open
const tell = (d, say) => {
  const body = d.querySelector('.sheet-body') || d;
  let n = d.querySelector('.notice.danger[data-dlg-say]');
  if (!n) {
    n = document.createElement('div');
    n.className = 'notice danger';
    n.setAttribute('role', 'alert');
    n.setAttribute('data-dlg-say', '');
    body.prepend(n);
  }
  n.textContent = say;
};

// the card is put into the page it opens over, and form="x" finds the FIRST #x of the document: a form id of the card that the page under it has too gets a unique one, and the card's form attributes follow
let unique = 0;
const uniqueForms = (card) => {
  for (const f of card.querySelectorAll('form[id]')) {
    const other = document.getElementById(f.id);
    if (!other || (host && host.contains(other))) continue;
    const was = f.id;
    const now = was + '-dlg' + (++unique);
    f.id = now;
    for (const c of card.querySelectorAll('[form]')) if (c.getAttribute('form') === was) c.setAttribute('form', now);
  }
};

const fill = (el, card) => {
  uniqueForms(card);
  el.className = card.className.replace('as-page', '').trim() + (el === host ? ' blocking' : ' as-page');
  el.setAttribute('aria-labelledby', card.getAttribute('aria-labelledby') || '');
  el.replaceChildren(...[...inert(card).childNodes].map((n) => document.adoptNode(n)));
};

// the field a card names (autofocus) has the cursor. Else a card that is opened to be read (data-rest, TaskSheet) keeps its fields calm, and with a finger every card does: the dialog itself has the focus, so a phone shows no keyboard
// over it; any other card starts in its first field.
const FIELDS = 'input:not([type=hidden]):not([disabled]), textarea, select';
const focusIn = (d) => {
  const named = d.querySelector('[autofocus]');
  const calm = !named && (d.querySelector('[data-rest]') || (matchMedia('(pointer: coarse)').matches && d.querySelector(FIELDS)));
  if (calm) d.tabIndex = -1;
  (named || (calm ? d : d.querySelector(FIELDS) || d.querySelector('.sheet-foot .btn:last-child') || d)).focus?.({ preventScroll: !named });
};

// the row a link of the window was followed from, by the address the window showed then: whoever comes back to that address (the way back of a card, Cancel) stands at that row again
const spots = new Map();
let shown = null;

// a press in a row of the window (add this one, switch that one) is answered with the same window: the row stays where it was under the eye. Null when there is nothing to keep: the press stood in no row
const placeOf = (key) => {
  const body = host?.querySelector('.sheet-body'), row = key?.closest('li, tr');
  if (!body || !row || !body.contains(row)) return null;
  return { title: host.querySelector('.sheet-title')?.textContent, at: [...body.querySelectorAll('li, tr')].indexOf(row), top: row.getBoundingClientRect().top, scroll: body.scrollTop };
};
// true when the new card is the same window (on the way back its first field does not take the cursor); a card that names a field or says that something is wrong is shown from there instead
const keepPlace = (was, back) => {
  const body = host.querySelector('.sheet-body');
  if (!was || !body || host.querySelector('.sheet-title')?.textContent !== was.title || host.querySelector((back ? '' : '[autofocus], ') + '.sheet-body [role=alert]:not([hidden]), .field.invalid')) return false;
  body.scrollTop = was.scroll;
  // rows out of sight have only a guessed height (content-visibility), so the row is measured again once they are drawn
  const settle = (times) => {
    const row = body.isConnected ? body.querySelectorAll('li, tr')[was.at] : null;
    if (!row) return;
    body.scrollTop += row.getBoundingClientRect().top - was.top;
    if (times > 0) requestAnimationFrame(() => settle(times - 1));
  };
  settle(2);
  const row = body.querySelectorAll('li, tr')[was.at], to = row?.querySelector('button:not([disabled]), a[href]') ?? host;
  if (to === host) host.tabIndex = -1;
  to.focus({ preventScroll: true });
  return true;
};

const show = (card, place = null, back = false) => {
  if (!host) {
    host = document.createElement('dialog');
    host.addEventListener('click', inside);
    host.addEventListener('submit', post);
    host.addEventListener('base:saving', (e) => { posted = true; saving = e.detail; });
    host.addEventListener('close', () => { const o = opener, again = posted, to = leaveTo, was = step; forget(); opener = null; posted = false; leaveTo = null; step = null; host.remove(); host = null; spots.clear(); shown = null; was?.done(); if (again) { done(to || location.href, was); return; } if (o && o.isConnected) o.focus({ preventScroll: true }); });
    // the Back gesture of Android closes a modal dialog by this event, without a key: an unsaved form asks, as with Escape (a file field's own "cancel" bubbles here too)
    host.addEventListener('cancel', (e) => { if (e.target !== host) return; e.preventDefault(); const sheet = host.querySelector('b-sheet[aria-modal]'); if (sheet) { sheet.close(); return; } const way = wayBack(host); if (way) open(null, way.href); else leaveOr(host, () => host.close()); });
    // a sheet inside the window takes Escape first; over a sheet or a side panel Escape belongs to this window alone: theirs would close too
    host.addEventListener('keydown', (e) => { if (e.key === 'Escape' && !host.querySelector('b-sheet[aria-modal]') && document.querySelector('b-sheet[aria-modal], b-panel')) e.stopPropagation(); });
    document.body.append(host);
  }
  fill(host, card);
  if (!host.open) host.showModal();
  const way = wayBack(host);
  if (!way) forget();
  step ??= opened({ el: host, close });      // a card that replaces a card keeps it
  if (way && !under) under = opened({ el: host, close: () => { under = null; const to = wayBack(host); if (to) open(null, to.href); } });
  if (!keepPlace(place, back)) focusIn(host);
};

const close = () => { if (host && host.open) host.close(); };

// an ordinary press on an ordinary link to a dialog page: not a way back, not one of another window or tab, and, on a page itself, not one to another view of that page
const ordinary = (a, e) => {
  if (e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey || a.target || a.getAttribute('rel') === 'external' || a.getAttribute('href').startsWith('#')) return false;
  if (a.matches('[download], [data-dialog], [data-back], [data-in-desk], .head-arrow') || a.closest('.page-back') || (a.matches('.capsule-item') && a.closest('dialog.as-page'))) return false;
  if (!host?.contains(a) && a.closest('dialog.blocking')) return false;      // the host is one itself: its links lead on
  const url = dialogUrl(a.href, location.href);
  return !!url && isDialogPage(url, pages) && (!!host?.contains(a) || new URL(a.href).pathname !== location.pathname);
};

// what came of it: 'card' (a card is shown), 'to' (the post was taken: the page loads again), '' (nothing: refused without a card, or no network)
const open = async (from, href, init, link = from) => {
  const url = dialogUrl(href, location.href);
  if (!url) { if (!init) location.assign(href); return ''; }
  if (!host) opener = from;
  const spot = init ? null : placeOf(link);
  // a link nobody marked, over a page: what is no card there (a redirect too) is the ordinary way to that address
  const lone = !host && from instanceof HTMLAnchorElement && !from.hasAttribute('data-dialog');
  try {
    const got = await send(url, init);
    if (got.card) {
      if (spot && shown) spots.set(shown, spot);
      show(got.card, init ? null : spots.get(url), true);
      if (!init) shown = url;
      return 'card';
    }
    if (got.say && host && host.open) { tell(host, got.say); return ''; }
    if (got.to && !lone) { await done(got.to); return 'to'; }
  } catch { /* the network failed: the plain way below */ }
  // from inside the dialog the new page takes the dialog's entry, as any link of a card does
  if (!init) { if (step?.open && from && host?.contains(from)) location.replace(url); else location.assign(url); }
  return '';
};

// a page that names what a window may change (SwapPart.AfterDialog, decision 1053): only those parts are taken from the page the save led to, when it is this one; nothing loads again and the scroll place stays
const swapped = async (to) => {
  const names = [...document.querySelectorAll('[data-swap][data-swap-dialog]')].map((n) => n.dataset.swap);
  const url = new URL(to, location.href);
  if (!names.length || url.pathname !== location.pathname) return false;
  try {
    const answer = await fetch(url, { credentials: 'same-origin', headers: { Accept: 'text/html' } });
    if (!answer.ok || new URL(answer.url).pathname !== location.pathname) return false;
    await styled(answer);
    const next = new DOMParser().parseFromString(await answer.text(), 'text/html');
    const ask = new CustomEvent('base:swap-parts', { detail: { next, names, ok: false } });       // Swap.js does it; the page with such a part has linked it
    const x = scrollX, y = scrollY;
    document.dispatchEvent(ask);
    if (!ask.detail.ok) return false;
    if (url.href !== location.href) history.replaceState(history.state, '', url);
    scrollTo(x, y);
    return true;
  } catch { return false; }
};

const done = async (to, was = step) => {
  posted = false;
  const last = saving;
  saving = null;
  await last;
  const target = dialogUrl(to, location.href);
  // the question of a job key (JobKey.js, decision 995): the page stays, the key reads where the post led and goes on
  const key = opener?.closest?.('b-jobkey');
  close();
  await was?.done();      // the swap, the reload and the replace act on the page's own entry
  if (key?.follow) { key.follow(target || location.href); return; }
  if (await swapped(target || location.href)) return;
  let alive = false;
  try { alive = (await fetch(location.pathname + location.search, { credentials: 'same-origin', headers: { 'X-Base-Probe': '1' } })).ok; } catch { /* the page is not there */ }
  if (alive) { location.reload(); return; }
  // the page under the window is gone (what it showed was deleted): the place before it, else where the server said
  const place = await elsewhere();
  sent();
  location.replace(place ?? (target || '/'));
};

const elsewhere = async () => {
  for (const { at } of before()) {
    try { if ((await fetch(at, { credentials: 'same-origin', headers: { 'X-Base-Probe': '1' } })).ok) return at; } catch { /* the next one */ }
  }
  return null;
};

// links of the card: a dialog link loads into this dialog (Delete inside Edit); the cross and Cancel close it
function inside(e) {
  const a = e.target instanceof Element ? e.target.closest('a[href]') : null;
  if (!a || e.defaultPrevented || e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return;
  if (a.hasAttribute('data-dialog')) { e.preventDefault(); open(null, a.href, undefined, a); return; }
  // only the way back closes: the cross of the head and a link to the same address (Cancel); another link of the foot (Calendar's "More options") is followed (decision 568)
  const cross = a.closest('dialog')?.querySelector('.sheet-head a[href]');
  if (a.closest('.sheet-head, .sheet-foot') && dialogUrl(a.href, location.href) && (!cross || a === cross || a.href === cross.href)) { e.preventDefault(); leaveTo = a.href; close(); }
}

/** Whether a click on a link of the dialog leaves the page plainly: then the dialog's entry becomes the new page (no empty step is left). */
const plainLeave = (a, e) => leaves(a, e) && !a.getAttribute('target') && !a.hasAttribute('data-dialog') && !a.hasAttribute('data-in-desk') && /^https?:$/.test(a.protocol)
  && !(a.hash && a.pathname + a.search === location.pathname + location.search);

// on the window, after every other handler of the click (LeaveGuard.js, an app's own, the desk) has had its say
addEventListener('click', (e) => {
  const a = e.target instanceof Element ? e.target.closest('a[href]') : null;
  if (a && !e.defaultPrevented && ordinary(a, e)) { e.preventDefault(); open(a, a.href); return; }
  if (!a || e.defaultPrevented || !step?.open || !host?.contains(a) || !plainLeave(a, e)) return;
  e.preventDefault();
  location.replace(a.href);
});

// a form of the card over the page that only asks (a filter bar in a window): its answer is shown in the window, the page under it stays. The field somebody types in keeps the cursor, and only the last answer counts
let asks = 0;
const askInside = async (e, form) => {
  const url = new URL(form.action, location.href);
  url.search = new URLSearchParams([...new FormData(form, e.submitter)].filter(([, value]) => value !== ''));
  const to = dialogUrl(url.href, location.href);
  if (!to) return;
  e.preventDefault();
  form.closest('b-sheet')?.close?.();
  const mine = ++asks;
  let got = {};
  try { got = await send(to); } catch { /* the plain way below */ }
  if (mine !== asks || !host) return;
  if (!got.card) { location.assign(to); return; }
  const was = host.contains(document.activeElement) ? document.activeElement : null, typed = was?.value, at = was?.type === 'search' || was?.type === 'text' ? was.selectionStart : null;
  show(got.card);
  shown = to;
  const now = was?.name ? host.querySelector(`[name="${CSS.escape(was.name)}"]`) : null;
  if (!now) return;
  if (at !== null) now.value = typed;      // what was typed while the answer was on its way
  now.focus({ preventScroll: true });
  if (at !== null) now.setSelectionRange(at, at);
};

async function post(e) {
  const form = e.target;
  if (form instanceof HTMLFormElement && e.currentTarget === host && methodOf(form) === 'get' && !e.defaultPrevented) { askInside(e, form); return; }
  // someone in the window took it already (a <b-swap> posts and changes its own parts, a passkey asks first): sent here too it would go out twice
  if (!(form instanceof HTMLFormElement) || methodOf(form) !== 'post' || e.defaultPrevented) return;
  if (form.hasAttribute('data-native')) return;      // the browser sends this one itself: a whole page load (decision 1156)
  e.preventDefault();
  // one post at a time: a second tap or Enter while the first is on its way does nothing, so a bank login is never sent twice (Finanzen, 15 Dec)
  if (sending.has(form)) return;
  const place = e.currentTarget === host ? placeOf(e.submitter) : null;
  const own = e.currentTarget;      // read before the await: after the dispatch it is null, and null is also what host is before a dialog was opened
  const data = new FormData(form, e.submitter);
  const multipart = (form.enctype || '').startsWith('multipart');
  const button = e.submitter || form.querySelector('button[type=submit], button:not([type])');
  // a card that is the page: the post says where the person came from (a card over a page stays on it)
  const places = own === host ? null : placesFor(form, e.submitter);
  if (places?.text) data.set('_back', places.text);
  if (places) sent();
  sending.add(form);
  form.setAttribute('aria-busy', 'true');
  button?.classList.add('busy');     // the kit's spinner on the button; it also takes no more taps
  let got = {};
  let leaving = false;
  try {
    // a button's formAction is the page's own address when it has no formaction attribute (HTML), so the form's action counts then (Calendar, 12 Dec)
    try { got = await send(dialogUrl(e.submitter && e.submitter.hasAttribute('formaction') ? e.submitter.formAction : form.action, location.href) || location.pathname, { method: 'POST', body: multipart ? data : new URLSearchParams(data) }); } catch { /* below */ }
    if (got.card) { if (own === host) { posted = true; show(got.card, place); } else fill(own, got.card); return; }
    if (got.say && own && own.open) { tell(own, got.say); return; }
    if (got.to) { if (own === host) await done(got.to); else { leaving = true; location.replace(dialogUrl(got.to, location.href) || '/'); } return; }
    leaving = true;
    form.submit();
  } finally {
    // the page goes away: the form stays busy until it is gone, so nothing is sent again meanwhile
    if (!leaving) {
      sending.delete(form);
      form.removeAttribute('aria-busy');
      button?.classList.remove('busy');
    }
  }
}
const sending = new WeakSet();

document.addEventListener('click', (e) => {
  const a = e.target instanceof Element ? e.target.closest('a[data-dialog][href]') : null;
  // a way of a window (NavLink.Dialog) in a card that is the page itself is followed: there is no dialog to load it into
  if (!a || (a.matches('.capsule-item') && a.closest('dialog.as-page')) || a.closest('dialog.blocking') || e.defaultPrevented || e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey || a.target) return;
  if (!dialogUrl(a.href, location.href)) return;
  e.preventDefault();
  open(a, a.href);
});

// a form marked data-dialog (the choosing of rows: its answer is a question) shows its answer as a dialog; so does one button of a form marked data-dialog (its own address), while the form's other buttons post as ever
document.addEventListener('submit', (e) => {
  const form = e.target;
  const one = e.submitter?.hasAttribute('data-dialog') ? e.submitter : null;
  if (!(form instanceof HTMLFormElement) || !(one || form.hasAttribute('data-dialog')) || e.defaultPrevented) return;
  e.preventDefault();
  opener = e.submitter || null;
  // the form hears what came of it (a dragged block goes back unless its post was taken)
  // files are not sent with a question (a form's data as an address holds their names alone)
  open(opener, one?.hasAttribute('formaction') ? one.formAction : form.action, { method: 'POST', body: new URLSearchParams(new FormData(form, e.submitter)) })
    .then((got) => form.dispatchEvent(new CustomEvent('base:answered', { detail: got })));
});

// a dialog that is the page itself: the same post, and the saved form is replaced in the history
onPage(() => {
  // a soft page change takes the dialog away with the old body, without a close: it is forgotten, so the next one is made new
  if (host && !host.isConnected) { host = null; opener = null; step = null; under = null; posted = false; leaveTo = null; }
  for (const page of document.querySelectorAll('dialog.sheet.as-page, dialog.sheet:has(form#really-form)')) page.addEventListener('submit', post);
});
