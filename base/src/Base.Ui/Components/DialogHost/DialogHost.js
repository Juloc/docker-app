// The dialog over the page (decision 483, pattern P3): a link or button marked data-dialog (LinkButton.Dialog, MenuItem.Link(dialog: true), a selection form) opens the card of its address as a modal <dialog> over the
// page the person is on. The address is fetched, only from this origin (DialogUrl.js), and only the card (dialog.sheet.as-page) is taken from the answer, but the "Really?" card (decision 762: it holds form#really-form and stands after the page's own card) when the answer has one. The form of the card posts as it always did (by fetch, with the
// session's token it carries); on success the page underneath loads again in place (or, when it is gone because the thing it showed was deleted, the person goes where the server's redirect says) and the toast of the redirect
// shows there; a card that comes back (a mistake in a field, the next step) replaces the content of the dialog, and closing it after that loads the page again. Without this script the address is a page of the shell (PAGE-01). A card that is already a page (the address typed or reloaded)
// posts the same way and replaces its history entry, so Back never returns to a form that was saved (A32). Focus goes into the dialog and back to what opened it.
import { dialogUrl } from './DialogUrl.js';
import { styled, onPage, inert } from './dom.js';
import './LeaveGuard.js';        // an edit in the dialog asks before it is closed unsaved
import './DatePicker.js';        // the server writes the button of a date finished: without this script it would be dead in a dialog, a card brings none
import './WhenRow.js';           // and the end of day, from and to follows the start there too
import './FoldRow.js';           // a row of an entry sheet in a dialog keeps its head in step: a card brings no scripts of its own

const ASK = { 'X-Base': '1', 'X-Base-Dialog': '1' };
let host = null;
let opener = null;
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
  await styled(r);        // the stylesheets of the dialog's parts come first: the card is never shown without its look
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

// a card that is opened to be read (data-rest, TaskSheet) keeps its fields calm: the dialog itself has the focus, so a phone shows no keyboard; a field with autofocus still wins
const focusIn = (d) => (!d.querySelector('[autofocus]') && d.querySelector('[data-rest]') ? Object.assign(d, { tabIndex: -1 }) : d.querySelector('[autofocus], input:not([type=hidden]):not([disabled]), textarea, select') || d.querySelector('.sheet-foot .btn:last-child') || d).focus?.({ preventScroll: true });

const show = (card) => {
  if (!host) {
    host = document.createElement('dialog');
    host.addEventListener('click', inside);
    host.addEventListener('submit', post);
    host.addEventListener('base:saving', (e) => { posted = true; saving = e.detail; });
    host.addEventListener('close', () => { const o = opener, again = posted, to = leaveTo; opener = null; posted = false; leaveTo = null; host.remove(); host = null; if (again) { done(to || location.href); return; } if (o && o.isConnected) o.focus({ preventScroll: true }); });
    document.body.append(host);
  }
  fill(host, card);
  if (!host.open) host.showModal();
  focusIn(host);
};

const close = () => { if (host && host.open) host.close(); };

// what came of it: 'card' (a card is shown), 'to' (the post was taken: the page loads again), '' (nothing: refused without a card, or no network)
const open = async (from, href, init) => {
  const url = dialogUrl(href, location.href);
  if (!url) { if (!init) location.assign(href); return ''; }
  if (!host) opener = from;
  try {
    const got = await send(url, init);
    if (got.card) { show(got.card); return 'card'; }
    if (got.say && host && host.open) { tell(host, got.say); return ''; }
    if (got.to) { await done(got.to); return 'to'; }
  } catch { /* the network failed: the plain way below */ }
  if (!init) location.assign(url);
  return '';
};

const done = async (to) => {
  posted = false;
  const last = saving;
  saving = null;
  await last;
  const target = dialogUrl(to, location.href);
  // the question of a job key (JobKey.js, decision 995): the page stays, the key reads where the post led and goes on
  const key = opener?.closest?.('b-jobkey');
  close();
  if (key?.follow) { key.follow(target || location.href); return; }
  let alive = false;
  try { alive = (await fetch(location.pathname + location.search, { credentials: 'same-origin', headers: { 'X-Base-Probe': '1' } })).ok; } catch { /* the page is not there */ }
  if (alive) location.reload(); else location.replace(target || '/');
};

// links of the card: a dialog link loads into this dialog (Delete inside Edit); the cross and Cancel close it
function inside(e) {
  const a = e.target instanceof Element ? e.target.closest('a[href]') : null;
  if (!a || e.defaultPrevented || e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return;
  if (a.hasAttribute('data-dialog')) { e.preventDefault(); open(null, a.href); return; }
  // only the way back closes: the cross of the head and a link to the same address (Cancel); another link of the foot (Calendar's "More options") is followed (decision 568)
  const cross = a.closest('dialog')?.querySelector('.sheet-head a[href]');
  if (a.closest('.sheet-head, .sheet-foot') && dialogUrl(a.href, location.href) && (!cross || a === cross || a.href === cross.href)) { e.preventDefault(); leaveTo = a.href; close(); }
}

async function post(e) {
  const form = e.target;
  if (!(form instanceof HTMLFormElement) || (form.method || '').toLowerCase() !== 'post') return;
  e.preventDefault();
  // one post at a time: a second tap or Enter while the first is on its way does nothing, so a bank login is never sent twice (Finanzen, 15 Dec)
  if (sending.has(form)) return;
  const own = e.currentTarget;      // read before the await: after the dispatch it is null, and null is also what host is before a dialog was opened
  const data = new FormData(form, e.submitter);
  const multipart = (form.enctype || '').startsWith('multipart');
  const button = e.submitter || form.querySelector('button[type=submit], button:not([type])');
  sending.add(form);
  form.setAttribute('aria-busy', 'true');
  button?.classList.add('busy');     // the kit's spinner on the button; it also takes no more taps
  let got = {};
  let leaving = false;
  try {
    // a button's formAction is the page's own address when it has no formaction attribute (HTML), so the form's action counts then (Calendar, 12 Dec)
    try { got = await send(dialogUrl(e.submitter && e.submitter.hasAttribute('formaction') ? e.submitter.formAction : form.action, location.href) || location.pathname, { method: 'POST', body: multipart ? data : new URLSearchParams(data) }); } catch { /* below */ }
    if (got.card) { if (own === host) { posted = true; show(got.card); } else fill(own, got.card); return; }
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
  if (!a || a.closest('dialog.blocking') || e.defaultPrevented || e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey || a.target) return;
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
  if (host && !host.isConnected) { host = null; opener = null; posted = false; leaveTo = null; }
  for (const page of document.querySelectorAll('dialog.sheet.as-page, dialog.sheet:has(form#really-form)')) page.addEventListener('submit', post);
});
