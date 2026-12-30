// What a browser keeps is one person's (decision 1156), in every app: the page carries a mark of the person, and before any other script reads storage a different mark clears this origin's local and session storage
// and its caches. Where no mark is kept yet (the first page after an update) nothing is cleared. The service worker and its push subscription stay.
(() => {
  const who = document.querySelector('meta[name="base-person"]')?.content;
  if (!who) return;
  const turn = (name) => {
    try {
      const store = window[name], last = store.getItem('base.person');
      if (last === who) return false;
      if (last) store.clear();
      store.setItem('base.person', who);
      return !!last;
    } catch { return false; }          // storage is off: nothing is kept
  };
  const other = turn('localStorage');
  turn('sessionStorage');
  if (other && window.caches) caches.keys().then((names) => Promise.all(names.map((n) => caches.delete(n)))).catch(() => {});
})();
