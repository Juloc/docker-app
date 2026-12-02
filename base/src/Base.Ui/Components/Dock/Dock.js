/* Once, at load, and only an improvement (PAGE-01): the pill scrolls so your place is in the middle; a whole number of a number box counts up. No listener. */
const pill = document.querySelector('.tabs-scroll');
const here = pill?.querySelector('[aria-current="page"]');
if (pill && here) pill.scrollLeft = Math.max(0, here.offsetLeft + here.offsetWidth / 2 - pill.clientWidth / 2);
if (!matchMedia('(prefers-reduced-motion: reduce)').matches)
  for (const el of document.querySelectorAll('.number-value')) {
    const to = el.childElementCount === 0 && /^\d{1,9}$/.test(el.textContent) ? +el.textContent : 0;
    const t0 = performance.now();
    const step = (t) => { const p = Math.min(1, (t - t0) / 900); el.textContent = Math.round(to * (1 - (1 - p) ** 3)); if (p < 1) requestAnimationFrame(step); };
    if (to) requestAnimationFrame(step);
  }
