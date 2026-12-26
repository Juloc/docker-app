// A link with data-in-desk (LinkButton.InDesk, MenuItem.InDesk; decision 1049): in a window of the desk a plain click asks the desk, this page's parent at the SAME origin, to open the app of the address as a window; the desk decides.
// A link that leads there over a path of this server (a done job's key) names the app's address in the attribute.
// Its "no", or no answer in 300 ms, follows the link in a new tab. The desk opens its window only after this page's "go", so exactly one of the two happens. Outside the desk, with a modifier or a middle click the link is as written.
const WAIT_MS = 300;

const inDesk = () => {
  try { return window.parent !== window && window.parent.location.origin === location.origin; } catch { return false; }      // another origin around it: not the desk's own page
};

function ask(link) {
  const href = link.href;
  const { port1, port2 } = new MessageChannel();
  let done = false;
  const tab = () => { if (done) return; done = true; port1.close(); window.open(href, '_blank', 'noopener,noreferrer'); };
  const timer = setTimeout(tab, WAIT_MS);
  port1.addEventListener('message', (e) => {
    if (done) return;
    clearTimeout(timer);
    if (e.data !== true) { tab(); return; }
    done = true;
    port1.postMessage('go');
  });
  port1.start();
  window.parent.postMessage({ t: 'base.desk.app', url: link.dataset.inDesk || href, title: link.dataset.title ?? '' }, location.origin, [port2]);
}

document.addEventListener('click', (e) => {
  if (e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
  const link = e.target instanceof Element ? e.target.closest('a[data-in-desk][href]') : null;
  if (!link || !inDesk()) return;
  e.preventDefault();
  // the line was chosen: its menu does not stay open behind the new window. A <b-menu> closes by its <details>, as Menu.js closes it (that also takes a row's list out of the top layer); else it is a popover
  const details = link.closest('b-menu > details[open]');
  if (details) details.open = false;
  else {
    const menu = link.closest('[popover]');
    if (menu?.matches(':popover-open')) menu.hidePopover();
  }
  ask(link);
});
