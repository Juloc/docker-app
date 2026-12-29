// A server that runs another version than this page was made with says so on the answers the page gets anyway (Server-Timing "build", decision 1146; no polling). The next link of this app is then a plain load, past whatever the page
// would have done in place with its old scripts. A page that holds something unsaved, or a frame (what a person typed in there cannot be seen), is never loaded again by this. Return.js imports it on every page of the frame, Desk.js on the desk.
const build = (entry) => entry?.serverTiming?.find((t) => t.name === 'build')?.description;
const mine = build(performance.getEntriesByType('navigation')[0]);

const changed = (c) => {
  if (c instanceof HTMLSelectElement) {
    const set = [...c.options].some((o) => o.defaultSelected);
    return set || c.multiple ? [...c.options].some((o) => o.selected !== o.defaultSelected) : c.selectedIndex > 0;
  }
  if (c.type === 'checkbox' || c.type === 'radio') return c.checked !== c.defaultChecked;
  return !['button', 'submit', 'reset', 'image'].includes(c.type) && c.value !== c.defaultValue;
};

if (mine) {
  let stale = false, edited = false, away = 0;
  new PerformanceObserver((list) => {
    for (const e of list.getEntries()) if (e.initiatorType === 'fetch' && build(e) && build(e) !== mine) stale = true;
  }).observe({ type: 'resource', buffered: true });
  const unsaved = () => edited || !!document.querySelector('iframe, form[data-guard="changed"]') || [...document.querySelectorAll('input, textarea, select')].some(changed);
  document.addEventListener('input', (e) => { if (e.target.isContentEditable) edited = true; }, true);
  // an installed app that comes back after hours: one question, so that the first press already knows
  document.addEventListener('visibilitychange', () => {
    if (document.visibilityState === 'hidden') { away = Date.now(); return; }
    if (away && Date.now() - away > 600_000) fetch('/api/health', { cache: 'no-store' }).then((r) => r.text()).catch(() => {});     // read to the end: only then the browser notes the answer
    away = 0;
  });
  addEventListener('click', (e) => {
    if (!stale || e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
    const link = e.target instanceof Element ? e.target.closest('a[href]') : null;
    if (!link || link.matches('[download], [target]:not([target="_self"]), [data-frame], [data-shot], .gal-item, .gal-strip a, [href^="#"]')) return;
    const url = new URL(link.href);
    if (url.origin !== location.origin || (url.hash && url.pathname + url.search === location.pathname + location.search) || unsaved()) return;
    e.preventDefault();
    e.stopImmediatePropagation();
    location.assign(url.href);
  }, true);
}
