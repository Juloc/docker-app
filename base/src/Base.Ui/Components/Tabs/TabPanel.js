// <b-tabs>: stands inside a tab panel that has a name (data-swap="name"). A plain click on a link of the panel that leads to this page's own path (another tab, a season, the view) fetches that address, puts the
// panel of the answer in place of this one and changes the address; the page does not jump and the list the person came from stays one step back. Whatever cannot be done safely (another path, a link with a
// dialog or a target, a modifier key, an answer without the panel, a new build of the server) is a plain load of the address (PAGE-01). No script of the answer's body runs.
import { styled, linked } from './dom.js';
import { good, assetPlan } from './SoftNavPlan.js';

const assets = (doc) => [...doc.querySelectorAll('link[rel="stylesheet"], script[type="module"][src]')].map((el) => el.getAttribute('href') ?? el.getAttribute('src'));
let run = 0;

async function show(panel, url, stay = false) {
  const mine = ++run, name = panel.dataset.swap;
  panel.setAttribute('aria-busy', 'true');
  try {
    const answer = await fetch(url, { headers: { Accept: 'text/html' }, credentials: 'same-origin' });
    if (!good({ status: answer.status, type: answer.headers.get('Content-Type'), answerUrl: answer.url, pageUrl: location.href })) throw new Error('no page');
    const next = new DOMParser().parseFromString(await answer.text(), 'text/html');
    const fresh = next.querySelector(`.tab-panel[data-swap="${CSS.escape(name)}"]`);
    const plan = assetPlan(assets(document), assets(next));
    if (!fresh || plan.stale) throw new Error('not this page');
    await styled(answer);
    await linked(plan.styles);
    if (mine !== run || !panel.isConnected) return;        // another tab was pressed meanwhile
    const copy = document.importNode(fresh, true);
    for (const script of copy.querySelectorAll('script')) script.remove();
    const had = panel.contains(document.activeElement) ? document.activeElement : null;
    const pressed = had?.getAttribute('href'), id = had?.id;
    panel.replaceWith(copy);
    history.replaceState(history.state, '', url);
    for (const src of plan.scripts) {
      const script = document.createElement('script');
      script.type = 'module';
      script.src = src;
      document.head.append(script);
    }
    if (had) ((id && copy.querySelector('#' + CSS.escape(id))) || [...copy.querySelectorAll('a[href]')].find((a) => a.getAttribute('href') === pressed))?.focus({ preventScroll: true });
    // a choice made far down (the seasons stay in view over a long list) begins at the top of the panel; what opens in place (data-stay: a volume, an edition) stays where it is
    if (!stay && copy.getBoundingClientRect().top < 0) copy.scrollIntoView({ block: 'start' });
  } catch {
    if (mine === run) location.assign(url);
  }
}

class BTabs extends HTMLElement {
  #panel = null;

  #click = (e) => {
    const link = e.target instanceof Element ? e.target.closest('a[href]') : null;
    if (!link || e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
    if (link.target || link.hasAttribute('download') || link.hasAttribute('data-dialog')) return;
    const url = new URL(link.href, location.href);
    if (url.origin !== location.origin || url.pathname !== location.pathname) return;
    e.preventDefault();
    if (url.href !== location.href) show(this.#panel, url.href, link.hasAttribute('data-stay'));
  };

  connectedCallback() {
    this.#panel = this.closest('.tab-panel[data-swap]');
    this.#panel?.addEventListener('click', this.#click);
  }

  disconnectedCallback() { this.#panel?.removeEventListener('click', this.#click); }
}

customElements.define('b-tabs', BTabs);
