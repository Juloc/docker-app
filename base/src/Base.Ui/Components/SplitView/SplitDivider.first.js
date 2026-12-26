// SplitDivider (SplitView.Divider): the sizes a person dragged, set on the root before the first paint (a classic script the head waits for). Kept in this browser, one per arrangement. The stylesheet holds them in their limits.
(() => {
  for (const way of ['side', 'below']) {
    let px = 0;
    try { px = Number.parseInt(localStorage.getItem('base.split.size.' + way), 10); } catch { /* storage is off: the defaults stand */ }
    if (px > 0) document.documentElement.style.setProperty('--split-' + way, px + 'px');
  }
})();
