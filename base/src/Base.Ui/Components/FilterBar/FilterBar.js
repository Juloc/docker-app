// The filter bar's instant apply (FilterBar.cs; PAGE-01: the bar is a plain GET form that works alone, this script only sends it sooner). With script every change of a filter submits the form at once: a choice,
// each date (picked or cleared), the yes-or-no box, a box of the "several choices" list when its list closes; the search submits when typing pauses (400 ms) and on Enter, and the caret comes back to the search
// after the page has loaded again. The Apply button is hidden (data-auto on the form); without script it stays. The phone's sheet holds the same controls in a form of its own and applies the same way (the
// page loads again, so the sheet is closed afterwards).
const PAUSE = 400;
const KEY = 'fb-search-focus';

const send = (form) => { if (form.isConnected) form.requestSubmit(); };

function watch(form) {
  form.dataset.auto = '';
  const search = form.querySelector('.list-bar-search input');
  let timer = 0;
  const later = () => { clearTimeout(timer); timer = setTimeout(() => { sessionStorage.setItem(KEY, '1'); send(form); }, PAUSE); };
  if (search) {
    search.addEventListener('input', later);
    search.addEventListener('keydown', (e) => { if (e.key === 'Enter') { e.preventDefault(); clearTimeout(timer); sessionStorage.setItem(KEY, '1'); send(form); } });
  }
  // a several-choices list stays open while boxes are ticked: it applies when the list closes (the dropdown removes its "open" class)
  const pending = new Set();
  const closing = new MutationObserver((records) => {
    for (const r of records) {
      const dd = r.target;
      if (!dd.classList.contains('open') && pending.delete(dd)) { send(form); return; }
    }
  });
  form.addEventListener('change', (e) => {
    const t = e.target;
    if (t === search) return;
    const dd = t.closest?.('b-dropdown');
    if (dd && t.multiple) { pending.add(dd); closing.observe(dd, { attributes: true, attributeFilter: ['class'] }); return; }
    send(form);
  });
}

for (const form of document.querySelectorAll('.fb-form, .fb-stack')) watch(form);

if (sessionStorage.getItem(KEY)) {
  sessionStorage.removeItem(KEY);
  const search = document.querySelector('.fb-form .list-bar-search input');
  if (search) { search.focus(); const n = search.value.length; search.setSelectionRange(n, n); }
}
