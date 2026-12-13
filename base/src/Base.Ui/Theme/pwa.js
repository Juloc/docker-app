/* =====================================================================
 * The one script a page of an installable app carries when no part of it needs script (1.0 step 6a). It registers the worker of the app, /sw.js, and offers a new version.
 * A new worker waits until the person agrees (decision 78): when one waits, a note in the flow of the page, with a button and a close button, says so; the button sends 'skip-waiting' and the page reloads once
 * the new worker has taken over. Plain module, no build step (CODE-06). The texts come as attributes of its own <script> tag (I18N-01); nothing is put into the page as HTML (SEC-05).
 * ===================================================================== */
if ('serviceWorker' in navigator) {
  const own = [...document.scripts].find((s) => s.src === import.meta.url);
  const message = own?.dataset.update ?? '';
  const button = own?.dataset.updateNow ?? '';
  const closeLabel = own?.dataset.close ?? '';
  // a worker that takes over the very first time is not an update: the page reloads only when an older worker held it
  const hadWorker = !!navigator.serviceWorker.controller;
  let reloading = false;
  navigator.serviceWorker.addEventListener('controllerchange', () => {
    if (!hadWorker || reloading) return;
    reloading = true;
    location.reload();
  });

  // the note stands in the flow, first in the page's main part, so it covers nothing (no toast over the content or the bar); a close button puts it away until the next page
  const offer = (worker) => {
    if (document.querySelector('.update-note')) return;
    const note = document.createElement('div');
    note.className = 'update-note';
    note.setAttribute('role', 'status');
    const text = document.createElement('span');
    text.className = 'update-note-text';
    text.textContent = message;
    const go = document.createElement('button');
    go.type = 'button';
    go.className = 'btn sm';
    go.textContent = button;
    go.addEventListener('click', () => worker.postMessage('skip-waiting'));
    const close = document.createElement('button');
    close.type = 'button';
    close.className = 'btn sm quiet icon-only update-note-close';
    close.setAttribute('aria-label', closeLabel);
    close.title = closeLabel;
    close.textContent = '\u00d7';
    close.addEventListener('click', () => note.remove());
    note.append(text, go, close);
    (document.getElementById('main') ?? document.body).prepend(note);
  };

  navigator.serviceWorker.register('/sw.js').then((registration) => {
    if (registration.waiting && navigator.serviceWorker.controller) offer(registration.waiting);
    registration.addEventListener('updatefound', () => {
      const worker = registration.installing;
      worker?.addEventListener('statechange', () => { if (worker.state === 'installed' && navigator.serviceWorker.controller) offer(worker); });
    });
  }).catch(() => { /* the app works without a worker: it is only not installable then */ });
}
