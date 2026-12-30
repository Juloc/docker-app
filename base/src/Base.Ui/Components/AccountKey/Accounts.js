// Several accounts on one browser (decision 1156): a page of an account that left must not stay open. What it kept in this browser is cleared by the next page (Person.first.js).
// a window of the desk may not load the whole page itself (its sandbox allows no top navigation): it asks the desk, which takes only this one word, from its own origin
window.addEventListener('message', (e) => { if (window.parent === window && e.origin === location.origin && e.data === 'base.switch-account') location.assign('/account-switch'); });
document.addEventListener('click', (e) => {
  if (window.parent === window || !(e.target instanceof Element) || !e.target.closest('a[href="/account-switch"][target="_top"]')) return;
  e.preventDefault();
  window.parent.postMessage('base.switch-account', location.origin);
});

const key = document.querySelector('a[data-account]');
if (key) {
  const me = key.dataset.account;
  if (typeof BroadcastChannel !== 'undefined') {
    const channel = new BroadcastChannel('base.account');
    channel.addEventListener('message', (e) => { if (e.data !== me) location.replace('/'); });
    channel.postMessage(me);
  }
}
