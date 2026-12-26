// <form data-guard>: a larger edit asks before it is left with unsaved changes (decision 877). A link of the page (the cross, Cancel, a place of the menu), Escape on its dialog and closing the tab ask; a submit and an unchanged form never
// do. The question is the base's own small dialog, written by the server inside the form (<template data-discard>); closing the tab can only get the browser's own question (beforeunload). The values are taken at the person's first touch
// of the form, so nothing changes at load. data-guard="changed": the server showed the form again after a mistake, so what stands in it is not stored.

import { onPage } from './dom.js';

/** The values of a form as one string; a file counts by its name and size. */
export function valuesOf(entries) {
  return JSON.stringify([...entries].map(([name, v]) => [name, typeof v === 'string' ? v : `${v.name}:${v.size}`]));
}

/** Whether a guarded form holds something unsaved: the server said so, or the values are no longer those of the first touch; never while it is being sent. */
export function unsaved({ marked, first, now, sent }) {
  if (sent) return false;
  return marked || (first !== undefined && first !== now);
}

/** Whether a click on this link leaves the page or closes the dialog (a new tab, a download, an anchor of the page and a modified click leave nothing). */
export function leaves(link, click) {
  if (click.button !== 0 || click.ctrlKey || click.metaKey || click.shiftKey || click.altKey) return false;
  const href = link.getAttribute('href');
  return !!href && !href.startsWith('#') && !link.hasAttribute('download') && !['_blank'].includes(link.getAttribute('target') || '');
}

const first = new WeakMap();
const now = (form) => valuesOf(new FormData(form));
const remember = (form) => { if (form?.hasAttribute?.('data-guard') && !first.has(form)) first.set(form, now(form)); };
const touched = (e) => remember(e.target instanceof Element ? e.target.closest('form[data-guard]') ?? e.target.form : null);
const dirty = (inside = document) => [...inside.querySelectorAll('form[data-guard]')].find((form) => unsaved({ marked: form.dataset.guard === 'changed', first: first.get(form), now: now(form), sent: 'sent' in form.dataset }));

function ask(form, go) {
  const made = form.querySelector('template[data-discard]');
  if (!made) return go();
  const dialog = document.importNode(made.content, true).firstElementChild;
  if (document.querySelector('dialog.asking-discard')) return;
  dialog.classList.add('asking-discard');
  dialog.addEventListener('click', (e) => {
    const drop = e.target.closest?.('[data-discard-drop]');
    if (!drop && !e.target.closest?.('[data-discard-keep]')) return;
    dialog.close();
    if (drop) { delete form.dataset.guard; go(); }
  });
  dialog.addEventListener('close', () => dialog.remove());
  document.body.append(dialog);
  dialog.showModal();
  dialog.querySelector('[data-discard-keep]')?.focus();
}

/**
 * The one question "ask when something unsaved is inside this element, else go" (Escape, the Back of the window over the page and the dialog's cancel, decision 1067): true when it asked, and `go` then runs only
 * on "drop"; else `go` has run already.
 */
export function leaveOr(inside, go) {
  const form = dirty(inside);
  if (!form?.querySelector('template[data-discard]')) { go(); return false; }
  ask(form, go);
  return true;
}

function start() {
  onPage(() => { for (const form of document.querySelectorAll('form[data-guard]')) remember(form); });      // also the forms a soft page change brings (decision 880)
  for (const type of ['focusin', 'pointerdown', 'keydown']) document.addEventListener(type, touched, true);
  document.addEventListener('input', (e) => { const f = e.target.form; if (f) delete f.dataset.sent; }, true);
  document.addEventListener('submit', (e) => { if (e.target.hasAttribute?.('data-guard')) e.target.dataset.sent = ''; });

  // before every other handler of the click (the dialog's close, a dialog link): prevented, they do nothing
  document.addEventListener('click', (e) => {
    const link = e.target instanceof Element ? e.target.closest('a[href]') : null;
    if (!link || e.defaultPrevented || !leaves(link, e)) return;
    const form = dirty();
    if (!form) return;
    e.preventDefault();
    e.stopPropagation();
    ask(form, () => link.click());
  }, true);

  // Escape closes the dialog of an edit (or follows the cross of a dialog page): asked first; a list, a menu or a popover that is open closes first
  document.addEventListener('keydown', (e) => {
    if (e.key !== 'Escape' || e.defaultPrevented || document.querySelector('.dd-list, [popover]:popover-open, details[open], dialog.asking-discard')) return;
    const form = dirty();
    const dialog = form?.closest('dialog');
    if (!dialog) return;
    e.preventDefault();
    e.stopImmediatePropagation();
    leaveOr(dialog, () => { if (dialog.matches(':modal')) dialog.close(); else dialog.querySelector('.sheet-head a[href]')?.click(); });
  }, true);

  addEventListener('beforeunload', (e) => { if (dirty()) { e.preventDefault(); e.returnValue = ''; } });
}

if (typeof document !== 'undefined') start();
