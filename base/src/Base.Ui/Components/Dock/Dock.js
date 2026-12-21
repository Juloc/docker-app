/* Once, at load, and only an improvement (PAGE-01): a whole number of a number box counts up. No listener. */
if (!matchMedia('(prefers-reduced-motion: reduce)').matches)
  for (const el of document.querySelectorAll('.trio b')) {
    const to = el.childElementCount === 0 && /^\d{1,9}$/.test(el.textContent) ? +el.textContent : 0;
    const t0 = performance.now();
    const step = (t) => { const p = Math.min(1, (t - t0) / 900); el.textContent = Math.round(to * (1 - (1 - p) ** 3)); if (p < 1) requestAnimationFrame(step); };
    if (to) requestAnimationFrame(step);
  }

/* Decision 806: the current place is centred in the swiping row (its own scrollLeft; the page stays). */
const row = document.querySelector('.shell-tabs .tabs-scroll'), cur = row?.querySelector('[aria-current="page"]');
const center = () => { if (cur && getComputedStyle(row).direction === 'ltr') row.scrollLeft = cur.offsetLeft - (row.clientWidth - cur.offsetWidth) / 2; };
center();

/* Look 3D (the approved phone bar): every slot is as wide as the names around it need (at least 58 px), the slots share the full row evenly when they need less (flex-grow, so it holds whatever the row's width was when this ran), and the row swipes when they need more; the key of a place (CSS) is its real slot minus 8 px, never narrower than its name
   plus 26 px, so it never touches a neighbour. Once, after the fonts are there. */
if (row) document.fonts.ready.then(() => {
  const tabs = [...row.children], w = tabs.map((a) => a.querySelector(':scope > span:last-child')?.scrollWidth ?? 0), key = (i) => Math.max(54, w[i] + 26);
  let slot = 58;
  for (let i = 0; i + 1 < w.length; i++) slot = Math.max(slot, (key(i) + w[i + 1]) / 2 + 6, (key(i + 1) + w[i]) / 2 + 6);
  tabs.forEach((a, i) => { a.style.flex = `1 0 ${Math.ceil(slot)}px`; a.style.setProperty('--kw', `${key(i)}px`); });
  center();
});
