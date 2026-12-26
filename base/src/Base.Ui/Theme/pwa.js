/* =====================================================================
 * The one script a page of an installable app carries when no part of it needs script (1.0 step 6a). It registers the worker of the app, /sw.js, and nothing more.
 * A new version needs no click (decision 742): the pages are never kept and the files are under the build id, so every page load already shows the newest version;
 * a new worker takes over by itself and asks nobody, and nothing reloads a page the person is on. Plain module, no build step (CODE-06).
 * And it takes the mark of a visit from outside (decision 1052) out of the address bar.
 * ===================================================================== */
// (as text: the rest of the query stays as it was written)
if (/[?&]_bounced=/.test(location.search)) {
  const rest = location.search.slice(1).split('&').filter((p) => !p.startsWith('_bounced=')).join('&');
  history.replaceState(history.state, '', location.pathname + (rest ? '?' + rest : '') + location.hash);
}
if ('serviceWorker' in navigator) {
  navigator.serviceWorker.register('/sw.js').catch(() => { /* the app works without a worker: it is only not installable then */ });
}
