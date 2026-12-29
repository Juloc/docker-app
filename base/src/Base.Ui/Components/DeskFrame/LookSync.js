// A page of a program in a window of the desk takes over what the person just changed at the hub (decision 1138). The desk says {t: "base.desk.look"} (dock.js checks its sender and loads this); the page then asks its OWN server a few
// times what counts for the person now (<html data-look>, written for people of the hub only) and, when it changed, loads itself again at its place. With something unsaved, or something playing, it does not: the next press of a link
// loads that page anew instead of swapping parts. Nothing of the desk is taken over, only the wish to look.
const WAITS = [0, 1000, 2000, 4000, 8000, 16000];
const PAGE = '/settings/appearance';
const SKIP = ['hidden', 'submit', 'button', 'reset', 'image', 'search'];

/** whether the page holds something a reload would lose */
export function busy(doc) {
  if (doc.querySelector('form[data-guard="changed"], [contenteditable]:not([contenteditable="false"])')) return true;
  if ([...doc.querySelectorAll('video, audio')].some((m) => !m.paused)) return true;
  return [...doc.querySelectorAll('input, textarea, select')].some((e) => {
    if (SKIP.includes(e.type) || e.form?.hasAttribute('data-autosave')) return false;
    if (e.type === 'checkbox' || e.type === 'radio') return e.checked !== e.defaultChecked;
    if (e.options) {
      const options = [...e.options];
      return options.some((o) => o.defaultSelected) ? options.some((o) => o.selected !== o.defaultSelected) : e.selectedIndex > 0;
    }
    return e.value !== e.defaultValue;
  });
}

async function fetched() {
  const answer = await fetch(PAGE, { credentials: 'same-origin', redirect: 'manual', headers: { Accept: 'text/html' }, signal: AbortSignal.timeout(8000) });
  if (!answer.ok) return null;
  return new DOMParser().parseFromString(await answer.text(), 'text/html').documentElement.getAttribute('data-look');
}

// the next press of a link of this server loads the page anew
function nextPress(e) {
  if (e.defaultPrevented || e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return;
  const link = e.target.closest?.('a[href]');
  if (!link || link.target || link.hasAttribute('download')) return;
  const to = new URL(link.href, location.href);
  if (to.origin !== location.origin || to.hash) return;
  e.preventDefault();
  e.stopImmediatePropagation();
  location.assign(to.href);
}

let turn = 0, waiting = false;

export async function lookAgain({ doc = document, get = fetched, wait = (ms) => new Promise((done) => setTimeout(done, ms)), reload = () => location.reload(), later = () => addEventListener('click', nextPress, true) } = {}) {
  const shown = doc.documentElement.getAttribute('data-look');
  if (shown === null) return;      // not a person of the hub: nothing of it comes from there
  const mine = ++turn;
  for (const ms of WAITS) {
    await wait(ms);
    if (mine !== turn) return;      // a newer word of the desk asks again
    let now = null;
    try { now = await get(); } catch { /* the server or the network is away: the next try */ }
    if (mine !== turn || now === null || now === shown) continue;
    if (!busy(doc)) reload();
    else if (!waiting) { waiting = true; later(); }
    return;
  }
}
