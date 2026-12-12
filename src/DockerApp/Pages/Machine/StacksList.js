// The stacks list: a row opens its containers at once, the live values are set in place, the sheet of a row comes over the list, and the choice "group by tag" is remembered.
// Without script the chevron, the "⋯" and the group links are plain links to the same list. No text of ours lives here (I18N-01).
import { subscribe } from '../c/stream.js';
import { fragment } from '../c/dom.js';

const list = document.querySelector('.stk');

// the note of an action that came back here is in the address (ran, res, job, stack): shown once, then taken out so a reload or a copied link does not repeat it
{
  const u = new URL(location.href);
  if (u.searchParams.has('ran')) { for (const k of ['ran', 'res', 'job', 'stack']) u.searchParams.delete(k); history.replaceState(null, '', u); }
}
const STATES = { ok: 'ok', warn: 'warn', blocked: 'bad', hidden: 'neu' };
const KINDS = ['ok', 'warn', 'bad', 'neu'];

// --- the address keeps which stacks are open: ?open=a,b, replaced in place (no step in the history)
const openNames = () => [...list.querySelectorAll('.stk-s.open')].map((s) => s.dataset.name).sort();
const keepOpen = () => {
  const url = new URL(location.href);
  const names = openNames();
  if (names.length) url.searchParams.set('open', names.join(',')); else url.searchParams.delete('open');
  history.replaceState(null, '', url);
};

const setOpen = async (block, open) => {
  const row = block.querySelector(':scope > .stk-row');
  const kids = block.querySelector(':scope > .stk-kids');
  block.classList.toggle('open', open);
  row.setAttribute('aria-expanded', String(open));
  if (open && !kids.firstElementChild && kids.dataset.kids) {
    try {
      const here = new URL(location.href);
      here.searchParams.delete('sheet');
      const url = new URL(kids.dataset.kids, location.href);
      url.searchParams.set('h', here.pathname + here.search);
      const res = await fetch(url, { headers: { 'X-Base-Part': '1', Accept: 'text/html' }, credentials: 'same-origin' });
      if (res.ok) kids.replaceChildren(fragment(await res.text()));
    } catch { /* the chevron's link still works */ }
  }
  keepOpen();
};

if (list) {
  list.addEventListener('click', (e) => {
    const target = e.target;
    if (!(target instanceof Element)) return;
    if (e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey) return;
    const chev = target.closest('.stk-chev');
    const row = target.closest('.stk-row.s');
    if (!row) return;
    // the name, a port, a button, a form: their own way; everything else on the row, and the chevron, opens it
    if (!chev && target.closest('a, button, input, form, .ab')) return;
    e.preventDefault();
    const block = row.parentElement;
    setOpen(block, !block.classList.contains('open'));
  });
}

// --- the sheet: the part is fetched and put over the list (the kit's .sheet, open); its close link closes it here
let sheet = null;
const closeSheet = () => { sheet?.remove(); sheet = null; const url = new URL(location.href); if (url.searchParams.has('sheet')) { url.searchParams.delete('sheet'); history.replaceState(null, '', url); } };
async function openSheet(key) {
  const here = new URL(location.href);
  here.searchParams.delete('sheet');
  const url = new URL('/parts/stacks-sheet', location.href);
  url.searchParams.set('s', key);
  url.searchParams.set('h', here.pathname + here.search);
  try {
    const res = await fetch(url, { headers: { 'X-Base-Part': '1', Accept: 'text/html' }, credentials: 'same-origin' });
    if (!res.ok) { location.href = new URL('?sheet=' + encodeURIComponent(key), here); return; }
    closeSheet();
    sheet = document.createElement('div');
    sheet.className = 'stk-sheetbox';
    sheet.replaceChildren(fragment(await res.text()));
    document.body.append(sheet);
  } catch { location.href = new URL('?sheet=' + encodeURIComponent(key), here); }
}
document.addEventListener('click', (e) => {
  const t = e.target instanceof Element ? e.target : null;
  if (!t) return;
  // the sheet of a row ("⋯"), in the stacks list, on a stack's page and on the containers list
  const more = t.closest('[data-sheet]');
  if (more && !t.closest('.stk-sheetbox') && !e.defaultPrevented && e.button === 0 && !e.metaKey && !e.ctrlKey && !e.shiftKey) { e.preventDefault(); openSheet(more.dataset.sheet); return; }
  if (t.closest('.stk-sheetbox [data-sheet-close]') || t.closest('.stk-sheetbox .sheet-scrim')) { e.preventDefault(); closeSheet(); }
});
document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && sheet) closeSheet(); });
// a sheet that the page itself wrote (the address names it): its close is the link back; with script it just closes
const own = document.querySelector('.stk-sheet');
if (own && !own.closest('.stk-sheetbox')) {
  const box = document.createElement('div');
  box.className = 'stk-sheetbox';
  own.previousElementSibling?.classList.contains('sheet-scrim') && box.append(own.previousElementSibling);
  box.append(own);
  document.body.append(box);
  sheet = box;
}

// --- live values: the stream's event "cell" sets the words of a cell of a row (data-id) and column (data-live)
const bar = (text) => {
  const p = parseFloat(text.replace(',', '.'));
  return Number.isFinite(p) && p > 0 ? Math.min(20, Math.max(1, Math.round(p / 25 * 20))) : 0;
};
if (list?.dataset.stream) {
  subscribe(list.dataset.stream, 'cell', (data) => {
    let v;
    try { v = JSON.parse(data); } catch { return; }
    if (!v || typeof v.row !== 'string' || typeof v.col !== 'string' || typeof v.text !== 'string') return;
    for (const row of list.querySelectorAll(`.stk-row[data-id="${CSS.escape(v.row)}"]`)) {
      for (const cell of row.querySelectorAll(`[data-live="${CSS.escape(v.col)}"]`)) {
        if (cell.textContent !== v.text) cell.textContent = v.text;
        if (typeof v.state === 'string' && STATES[v.state]) { cell.classList.remove(...KINDS); cell.classList.add('st', STATES[v.state]); }
      }
      if (v.col === 'state' && typeof v.state === 'string') row.querySelector(':scope > .dot')?.setAttribute('class', 'dot ' + (v.state === 'ok' ? 'ok' : v.state === 'warn' ? 'warn' : v.state === 'blocked' ? 'bad' : 'off'));
      if (v.col === 'cpu') for (const b of row.querySelectorAll('[data-live="bar"]')) b.className = 'stk-bar w' + bar(v.text);
    }
  });
}

// --- "group by tag" is remembered by the browser, as the person's choice; the address wins
const KEY = 'docker-stacks-group';
const url = new URL(location.href);
for (const set of document.querySelectorAll('.stk-group')) {
  set.addEventListener('click', (e) => { const a = e.target instanceof Element ? e.target.closest('[data-group-set]') : null; if (a) try { localStorage.setItem(KEY, a.dataset.groupSet); } catch { /* private mode */ } });
}
if (document.querySelector('.stk-group')) {
  let saved = null;
  try { saved = localStorage.getItem(KEY); } catch { /* private mode */ }
  if (!url.searchParams.has('group') && saved === 'tag') { url.searchParams.set('group', 'tag'); location.replace(url); }
}

// --- a phone: the search is an icon that opens the field (without script the field is simply shown)
const top = document.querySelector('.stk-top');
const find = top?.querySelector('.stk-find-btn');
if (top && find) {
  top.classList.add('js');
  if (new URL(location.href).searchParams.get('q')) top.classList.add('find-open');
  find.addEventListener('click', () => {
    const open = top.classList.toggle('find-open');
    find.setAttribute('aria-expanded', String(open));
    if (open) top.querySelector('input')?.focus();
  });
}
