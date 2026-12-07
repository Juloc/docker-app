// The tick boxes of a list (slice 3b): a list that follows the machine draws its rows again, and a drawn-again row has lost its tick. This remembers which boxes were ticked (by the form they belong to and their value) and ticks them again when
// rows arrive; it also shows the box in the header that ticks every row. Without this file the boxes and the bar still work (the page is that state at load); this only keeps a choice while the table is redrawn (PAGE-01).
(() => {
  const ticked = new Set();
  const keyOf = (box) => (box.getAttribute('form') || '') + '\u0000' + box.value;

  const reapply = (root) => {
    for (const box of root.querySelectorAll('input.dk-chk[name="t"]')) box.checked = ticked.has(keyOf(box));
    for (const all of root.querySelectorAll('input.dk-chk[data-all]')) all.hidden = false;
  };

  document.addEventListener('change', (event) => {
    const box = event.target;
    if (!(box instanceof HTMLInputElement) || !box.classList.contains('dk-chk')) return;
    if (box.hasAttribute('data-all')) {
      const table = box.closest('table');
      if (!table) return;
      for (const one of table.querySelectorAll('input.dk-chk[name="t"]')) {
        one.checked = box.checked;
        if (box.checked) ticked.add(keyOf(one)); else ticked.delete(keyOf(one));
      }
      return;
    }
    if (box.checked) ticked.add(keyOf(box)); else ticked.delete(keyOf(box));
  });

  const start = () => {
    reapply(document);
    new MutationObserver((changes) => {
      for (const change of changes)
        for (const node of change.addedNodes)
          if (node instanceof Element) reapply(node);
    }).observe(document.body, { childList: true, subtree: true });
  };

  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start); else start();
})();
