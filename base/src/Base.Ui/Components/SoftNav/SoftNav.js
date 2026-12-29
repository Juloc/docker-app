// THE ONE EXCEPTION to "no script changes a page on navigation" (UI-32, decision 1091): the frame with a bar that plays on (Shell.WriteFrameBar, a mini player). Nothing else writes b-softnav or loads this module; keep it so.
// <b-softnav>: a page change that keeps one element alive (a bar that plays sound). The frame writes it only when the app has a bar (BaseAppOptions.FrameBar). It works only while an element with data-keep="<name>"
// also carries data-keep-on; otherwise, and in a browser without the Navigation API, every link is a plain load (PAGE-01). Taken over: a get of this origin that would load a page. The page is fetched, its body put
// in place of this one and the living element put where the new page has its own; then the event base:page tells the scripts (onPage in dom.js). Whenever that cannot be done safely the address is loaded the
// plain way. Only this server's html is ever parsed, no script of a body runs, the content policy stays the document's (SEC-02, SEC-05). What is taken over is decided in SoftNavPlan.js.
import { linked, announce } from './dom.js';
import { takes, good, assetPlan, ownStyle, finalUrl, bare } from './SoftNavPlan.js';
import { onlyWindow } from './Step.js';        // a window over the page closing is no page change (decision 1067)

const SCRIPT_ROOT = ['data-live', 'data-frame-bar'];       // what scripts put on <html>; the server's page does not know them
const BUSY_AFTER = 300;                                    // a quick change shows no busy sign at all

let shown = bare(location.href);     // the address of the content in the page
let softened = false;                // a page of this document was changed softly
let clicked = null;                  // the link or form of the navigation now starting, for a browser without sourceElement

const assets = (doc) => [...doc.querySelectorAll('link[rel="stylesheet"], script[type="module"][src]')].map((el) => el.getAttribute('href') ?? el.getAttribute('src'));
const keeper = () => document.querySelector('[data-keep][data-keep-on]') ?? document.querySelector('[data-keep]');

function remember(event) {
  clicked = event.target instanceof Element ? (event.type === 'submit' ? event.submitter ?? event.target : event.target.closest('a[href], area[href]')) : null;
  setTimeout(() => { clicked = null; }, 0);
}

// the download a file answered with: the address goes back to the page that is shown, and the file is asked again as a download, which the browser saves
function download(url, type) {
  if (type === 'push') history.back(); else history.replaceState(history.state, '', shown);
  const a = document.createElement('a');
  a.href = url;
  a.download = '';
  a.click();
}

function syncHead(next) {
  document.title = next.title;
  document.documentElement.lang = next.documentElement.lang;
  for (const [from, to] of [[next.documentElement, document.documentElement], [next.body, document.body]]) {
    const own = (name) => (to === document.body || name.startsWith('data-')) && !SCRIPT_ROOT.includes(name);
    for (const { name } of [...to.attributes]) if (own(name) && !from.hasAttribute(name)) to.removeAttribute(name);
    for (const { name, value } of from.attributes) if (own(name)) to.setAttribute(name, value);
  }
  const was = document.head.querySelector('meta[name="base-desk"]'), now = next.head.querySelector('meta[name="base-desk"]');
  was?.remove();
  if (now) document.head.append(document.importNode(now, true));
}

// the new body takes the place of this one; the living element goes where the new page has its own, which is never made (its parts would start)
function swap(next, kept, fresh) {
  const body = document.body;
  const move = (parent, node, before) => { if (parent.moveBefore) parent.moveBefore(node, before); else parent.insertBefore(node, before); };
  const marker = next.createElement('div');
  marker.setAttribute('data-keep-here', '');
  fresh.replaceWith(marker);
  for (const node of next.body.querySelectorAll('script, noscript')) node.remove();
  const content = document.createDocumentFragment();
  for (const node of next.body.childNodes) content.append(document.importNode(node, true));
  document.dispatchEvent(new CustomEvent('base:page-new', { detail: content }));
  move(body, kept, null);
  while (body.firstChild !== kept) body.firstChild.remove();
  body.insertBefore(content, kept);
  const place = body.querySelector('[data-keep-here]');
  move(place.parentNode, kept, place);
  place.remove();
}

async function change(event, url, type) {
  const transition = navigation.transition;
  const main = () => document.querySelector('.shell-main');
  const busy = setTimeout(() => main()?.setAttribute('aria-busy', 'true'), BUSY_AFTER);
  // a plain load of the address, which the browser already shows; the wait never ends, so nothing moves before the new document is there
  const plain = () => { location.reload(); return new Promise(() => {}); };
  try {
    const answer = await fetch(url, { headers: { Accept: 'text/html' }, credentials: 'same-origin', signal: event.signal });
    if ((answer.headers.get('Content-Disposition') ?? '').startsWith('attachment')) { download(url, type); return; }
    if (!good({ status: answer.status, type: answer.headers.get('Content-Type'), answerUrl: answer.url, pageUrl: location.href })) return plain();
    // a server with another version (decision 1146, kit.js): a plain load, so this document and its scripts are new too
    const mine = performance.getEntriesByType('navigation')[0]?.serverTiming?.find((t) => t.name === 'build')?.description;
    const theirs = /build;desc="?([\w-]+)/.exec(answer.headers.get('Server-Timing') ?? '')?.[1];
    if (mine && theirs && mine !== theirs) return plain();
    const next = new DOMParser().parseFromString(await answer.text(), 'text/html');
    const kept = keeper();
    const fresh = kept && next.querySelector(`[data-keep="${CSS.escape(kept.dataset.keep)}"]`);
    if (!fresh) return plain();
    // a page with a style nonce has a content policy of its own, which this document does not get
    if (document.querySelector('meta[name="style-nonce"]') || next.querySelector('meta[name="style-nonce"]')) return plain();
    const plan = assetPlan(assets(document), assets(next));
    if (plan.stale) return plain();
    const wanted = new Set(assets(next));
    const sheets = () => [...document.querySelectorAll('link[rel="stylesheet"]')].filter((l) => ownStyle(l.getAttribute('href')));
    for (const link of sheets()) if (wanted.has(link.getAttribute('href'))) link.disabled = false;
    await linked(plan.styles);
    if (event.signal.aborted) return;
    syncHead(next);
    swap(next, kept, fresh);
    for (const link of sheets()) link.disabled = !wanted.has(link.getAttribute('href'));
    softened = true;
    const final = finalUrl(answer.url, url);
    shown = bare(final ?? url);
    // the scripts run on the new markup before it is painted, so nothing is seen to move into place
    document.dispatchEvent(new CustomEvent('base:page'));
    for (const src of plan.scripts) {
      const script = document.createElement('script');
      script.type = 'module';
      script.src = src;
      document.head.append(script);
    }
    announce(document.title);
    // after the browser has set the focus and the scroll place: the address of a redirect (changing it earlier would end this navigation)
    if (final) transition?.finished.then(() => history.replaceState(history.state, '', final), () => {});
  } catch {
    if (!event.signal.aborted) return plain();
  } finally {
    clearTimeout(busy);
    main()?.removeAttribute('aria-busy');
  }
}

function onNavigate(event) {
  const source = event.sourceElement ?? clicked;
  clicked = null;
  const url = event.destination.url;
  const from = source?.closest?.('a[href], area[href], form');
  const window_ = event.navigationType === 'traverse' && event.destination.sameDocument && onlyWindow(event.destination.index);
  const take = !window_ && takes({
    type: event.navigationType, canIntercept: event.canIntercept, hashChange: event.hashChange, download: event.downloadRequest, formData: event.formData,
    url, pageUrl: location.href, shownUrl: shown, sameDocument: event.destination.sameDocument,
    rel: from?.getAttribute('rel'), target: source?.getAttribute?.('formtarget') || from?.getAttribute('target'),
    keepOn: !!document.querySelector('[data-keep][data-keep-on]'), softened,
  });
  if (!take) {
    // the page's own change of the address (history.replaceState, a fragment) names the content that is shown
    if (event.destination.sameDocument && (window_ || event.navigationType !== 'traverse')) shown = bare(url);
    return;
  }
  event.intercept({ focusReset: 'after-transition', scroll: 'after-transition', handler: () => change(event, url, event.navigationType) });
}

let listening = false;

customElements.define('b-softnav', class extends HTMLElement {
  connectedCallback() {
    if (listening || !window.navigation) return;
    listening = true;
    document.addEventListener('click', remember, true);
    document.addEventListener('submit', remember, true);
    navigation.addEventListener('navigate', onNavigate);
  }

  connectedMoveCallback() {}
});
