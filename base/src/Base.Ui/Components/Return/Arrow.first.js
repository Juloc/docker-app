// Before the first paint (decision 1061), so nothing flashes or moves: the arrow of a page is shown usable when the tab has an earlier page to go to (as walk() of Return.js decides it), and is taken out when the desk said
// it draws its own (remembered for the session, only in a frame of a page that names a desk). Return.js keeps both right afterwards.
(() => {
  const root = document.documentElement;
  try {
    if (window.parent !== window && document.querySelector('meta[name="base-desk"]') && sessionStorage.getItem('base.backbar') === '1') root.classList.add('desk-back');
    const nav = window.navigation, now = nav?.currentEntry?.index ?? -1;
    if (now > 0 && nav.entries().slice(0, now).some((entry) => {
      const s = entry.getState()?.baseBack;
      return s?.u && !s.posted && !s.auto && !s.step && s.u.split(/[?#]/)[0] !== location.pathname;
    })) root.classList.add('can-back');
  } catch { /* storage or history is off: the arrow is as the server wrote it */ }
})();
