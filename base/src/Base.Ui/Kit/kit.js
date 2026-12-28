// Runs now and after each soft page change (event base:page); the same as onPage of dom.js, written here because this file imports nothing (the kit folder stands alone).
const onPage = (run) => { run(); document.addEventListener('base:page', () => run()); };

// A visit that landed with ?nodesk=1 (the desk led it here, decision 503): the mark is taken out of the address, the rest stays, so a copied address or a reload is the plain page (decision 509).
{
  const u = new URL(location.href);
  if (u.searchParams.has('nodesk')) { u.searchParams.delete('nodesk'); history.replaceState(history.state, '', u.pathname + u.search + u.hash); }
}

// The slider (class "rng", FormSlider): keeps --p, the share of the knob in percent, which the stylesheet paints as the filled part of the bar (CODE-06, no build). Without this script the slider
// works and posts as any range input; only its bar stays the soft track. One listener on the document, so a slider the page adds later is kept too.
const share = (input) => {
  const min = Number(input.min || 0), max = Number(input.max || 100), span = max - min;
  const rv = input.closest('.field, .fld')?.querySelector('.rv'); if (rv) rv.textContent = input.value + (rv.textContent.trim().endsWith('%') ? ' %' : '');
  const over = input.closest('.over-range')?.querySelector('[data-over-number]'); if (over) over.textContent = input.value + over.dataset.overNumber;     // OverRange
  input.style.setProperty('--p', (span > 0 ? Math.min(100, Math.max(0, ((Number(input.value) - min) / span) * 100)) : 0) + '%');
};
document.addEventListener('input', (e) => { if (e.target instanceof HTMLInputElement && e.target.classList.contains("rng")) share(e.target); });
onPage(() => { for (const input of document.querySelectorAll('input.rng')) share(input); });

// The sheet (class "sheet" on a <dialog>): a button with data-sheet-open="<id>" opens the sheet of that id (the open attribute: the page stays usable, DIALOG-01), a button with data-sheet-close inside it closes it.
// A sheet that is a page of its own (class "as-page") is open already and needs none of this. The segmented choice (.mini) and the switch move without script.
document.addEventListener('click', (e) => {
  const target = e.target instanceof Element ? e.target : null;
  const open = target?.closest('[data-sheet-open]');
  if (open) { const d = document.getElementById(open.getAttribute('data-sheet-open')); if (d instanceof HTMLDialogElement) d.setAttribute('open', ''); return; }
  const close = target?.closest('[data-sheet-close]');
  if (close) { const d = close.closest('dialog'); if (d instanceof HTMLDialogElement) d.removeAttribute('open'); return; }
  
});

// Escape on a dialog written as a page (.sheet.as-page, DialogCard): it follows the cross in the head, the link back, exactly as a click on it does. What is open on top closes first: a dropdown, a menu, a popover, a split
// button, a question; so the state is read before the others have handled the key (capture), and acted on after them (bubble). Nothing while a text is being composed (IME). Without script the page is as it was (PAGE-01).
let escapeBusy = false;
document.addEventListener('keydown', (e) => {
  escapeBusy = e.key === 'Escape' && !!document.querySelector('.dd-list, .menu:popover-open, [popover]:popover-open, details[open], .dialog[open]');
}, true);
document.addEventListener('keydown', (e) => {
  if (e.key !== 'Escape' || e.defaultPrevented || e.isComposing || e.keyCode === 229 || e.altKey || e.ctrlKey || e.metaKey || escapeBusy) return;
  const back = document.querySelector('.sheet.as-page:not(.cat-demo *) > .sheet-head a[href]');
  if (back instanceof HTMLElement) back.click();
});

// The segmented choice made of buttons (.mini): a thumb that slides to the pressed button; the switch that is a button (.sw, role="switch"); the stepper (.step) rolls its number. Markup written for the Family Design page works as it is.
const place = (m) => {
  const bs = [...m.querySelectorAll(':scope > button')];
  if (!bs.length) return;
  let t = m.querySelector(':scope > .thumb');
  if (!t) { t = document.createElement('span'); t.className = 'thumb'; t.setAttribute('aria-hidden', 'true'); m.prepend(t); }
  t.style.transform = 'translateX(' + Math.max(0, bs.findIndex((b) => b.getAttribute('aria-pressed') === 'true')) * 100 + '%)';
};
onPage(() => { for (const m of document.querySelectorAll('.mini')) place(m); });
document.addEventListener('click', (e) => {
  const t = e.target instanceof Element ? e.target : null;
  const seg = t?.closest('.mini > button');
  if (seg) { const m = seg.parentElement; for (const b of m.querySelectorAll(':scope > button')) b.setAttribute('aria-pressed', String(b === seg)); place(m); return; }
  const sw = t?.closest('button.sw[role="switch"]');
  if (sw) { sw.setAttribute('aria-checked', String(sw.getAttribute('aria-checked') !== 'true')); return; }
  const st = t?.closest('.step > button');
  if (st) { const s = st.parentElement, n = s.querySelector('b'), bs = s.querySelectorAll(':scope > button'); if (!n) return; const v = Math.max(5, (parseInt(n.textContent) || 0) + (st === bs[0] ? -5 : 5)); n.replaceChildren(); const sp = document.createElement('span'); sp.textContent = String(v); n.append(sp); }
});

// The eye of a password field (.pw, FormControl.Reveal): a plain button that turns the field to text and back. The stylesheet draws it only with script, from the first paint, so without script the field is the plain password field.
document.addEventListener('click', (e) => {
  const eye = e.target instanceof Element ? e.target.closest('.pw-eye') : null;
  const input = eye ? document.getElementById(eye.getAttribute('aria-controls') || '') : null;
  if (!(input instanceof HTMLInputElement)) return;
  const show = input.type === 'password';
  input.type = show ? 'text' : 'password';
  eye.setAttribute('aria-pressed', String(show));
});

// A secret shown once (.rc, ShownOnceBox): the Copy button puts the values on the clipboard, one per line. It stays hidden until this script has marked the page (as the eye above); the Download link is a plain link and needs no script.
// A copy or a download is the person having the secret, so the box "I kept it" (its own, or the form's "saved") is ticked for them. When the browser refuses the clipboard the values are selected, so the person can copy them by hand.
// The values are only read from the page and written to the clipboard: never into an address, the history or storage.
const kept = (box) => {
  const tick = box.querySelector('.rc-ack') ?? box.closest('form')?.querySelector('input[type="checkbox"][name="saved"]');
  if (!tick || tick.checked) return;
  tick.checked = true;
  tick.dispatchEvent(new Event('change', { bubbles: true }));
};
document.addEventListener('click', async (e) => {
  const at = e.target instanceof Element ? e.target : null;
  const box = at?.closest('.rc');
  const list = box?.querySelector('.codes');
  if (!box || !list) return;
  if (at.closest('.rc-download')) { kept(box); return; }
  if (!at.closest('.rc-copy')) return;
  const line = box.querySelector('.rc-done');
  const say = (ok) => { if (!line) return; line.textContent = (ok ? line.dataset.ok : line.dataset.no) ?? ''; line.classList.toggle('bad', !ok); };
  const text = [...list.children].map((c) => c.textContent).join('\n');
  try { await navigator.clipboard.writeText(text); }
  catch { const r = document.createRange(); r.selectNodeContents(list); const s = getSelection(); s.removeAllRanges(); s.addRange(r); say(false); return; }
  say(true);
  kept(box);
});

// A picture of an app icon (KIT-04, decision 824) that does not load is taken away, so the symbol or the letter under it (the icon's fallback) shows alone. The error event does not bubble, so one listener
// on the document catches it in the capture phase. Without this script an empty alt already draws nothing for a failed picture; this only makes it certain.
document.addEventListener('error', (e) => {
  const t = e.target;
  if (t instanceof HTMLImageElement && t.classList.contains('ico-img')) { t.parentElement?.classList.remove('has-img'); t.remove(); }
}, true);
