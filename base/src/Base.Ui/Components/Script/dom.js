// What every scripted part shares (CODE-06: plain modules, no library, no build). A part is a custom element WITHOUT shadow DOM around markup that already works; the browser starts
// it (connectedCallback) and stops it (disconnectedCallback) by itself, also when it arrives later inside a fragment. No text of a person lives here: every word a part shows comes
// from a data- attribute the server wrote (I18N-01).

/** Makes an element: h(tag, attributes, ...children). The attribute "text" sets the text content; every value is an attribute or text, never markup. */
export function h(tag, attrs, ...children) {
  const el = document.createElement(tag);
  for (const [name, value] of Object.entries(attrs || {})) {
    if (value === null || value === undefined || value === false) continue;
    if (name === 'text') el.textContent = value;
    else if (name === 'class') el.className = value;
    else el.setAttribute(name, value === true ? '' : String(value));
  }
  el.append(...children.flat().filter((c) => c !== null && c !== undefined && c !== false));
  return el;
}

const SVG = 'http://www.w3.org/2000/svg';

/** A press beside an open list of a filter bar only closes it: the click that follows does not reach what lies there (a row that would open, and the choice just made would be lost). A press inside the bar goes on as usual. */
export function onlyCloses(press, bar) {
  if (!bar || press.button !== 0 || bar.contains(press.target)) return;
  const stop = (click) => { click.preventDefault(); click.stopImmediatePropagation(); };
  const end = () => { for (const name of ['pointerup', 'pointercancel']) removeEventListener(name, end, true); setTimeout(() => removeEventListener('click', stop, true), 50); };
  addEventListener('click', stop, { capture: true, once: true });
  for (const name of ['pointerup', 'pointercancel']) addEventListener(name, end, true);
}

/** An icon of the sprite: the address of the file and the pack come from the element's data- attributes (written by the server, as it writes every icon). The set has one motif per name (decision 925), so "name-filled" is "name". */
export function icon(host, name) {
  const svg = drawn(host.dataset.icons + '#' + name.replace(/-filled$/, ''));
  if (host.dataset.pack === 'filled') svg.classList.add('filled');
  return svg;
}

/** The icon at an address the server wrote whole ("/a/id/icons.svg#name"). */
export function drawn(address) {
  const svg = document.createElementNS(SVG, 'svg');
  svg.setAttribute('class', 'icon');
  svg.setAttribute('aria-hidden', 'true');
  const use = document.createElementNS(SVG, 'use');
  use.setAttribute('href', address);
  svg.append(use);
  return svg;
}

/**
 * A part that arrives after the page brings its stylesheets (decision 862): the answer names them in the header X-Base-Styles (addresses of files of this server, comma separated). Each is linked in the head
 * when the page does not have it yet, and this waits until it has loaded (or failed, or five seconds have passed), so the part is never shown without its look. Call it before the part goes into the page.
 * The answer names the modules of its parts too (X-Base-Scripts): each the page lacks is linked (the browser runs a module once), so a part the page did not hold starts when it arrives.
 */
export async function styled(answer) {
  const list = (answer.headers.get('X-Base-Styles') || '').split(',').map((u) => u.trim()).filter((u) => /^\/a\/[0-9a-f]{16}\/[A-Za-z0-9._\/-]+\.css$/.test(u));
  await linked(list);
  const modules = (answer.headers.get('X-Base-Scripts') || '').split(',').map((u) => u.trim()).filter((u) => /^\/a\/[0-9a-f]{16}\/[A-Za-z0-9._\/-]+\.js$/.test(u));
  // a module that cannot load leaves the plain markup, which works without script
  await Promise.all(modules.map((src) => new Promise((resolve) => {
    if (document.head.querySelector(`script[src="${src}"]`)) return resolve();
    const script = document.createElement('script');
    script.addEventListener('load', resolve, { once: true });
    script.addEventListener('error', resolve, { once: true });
    setTimeout(resolve, 5000);
    script.type = 'module'; script.src = src; document.head.append(script);
  })));
}

/** Links each of these stylesheets of this server that the page lacks and waits until all have loaded (or failed, or five seconds have passed). The caller has checked the addresses. */
export async function linked(list) {
  await Promise.all(list.map((href) => new Promise((resolve) => {
    const done = () => resolve();
    const have = [...document.head.querySelectorAll('link[rel="stylesheet"]')].find((l) => l.getAttribute('href') === href);
    if (have && have.sheet) return done();
    const link = have || document.createElement('link');
    link.addEventListener('load', done, { once: true });
    link.addEventListener('error', done, { once: true });
    setTimeout(done, 5000);
    if (!have) { link.rel = 'stylesheet'; link.href = href; document.head.append(link); }
  })));
}

/**
 * Runs `run` now and again after each soft page change (the event base:page on document, SoftNav.js): for a module that does something once at load for the page's markup. Without a soft change it runs exactly once.
 * What `run` binds to an element of the page goes away with it; anything on document or window is registered once, outside `run`.
 */
export function onPage(run) {
  run();
  document.addEventListener('base:page', () => run());
}

/**
 * What of a fetched page or part must never come into this page: a script, and what stands there for a browser without script. A noscript is parsed without script here, so its content is real elements: the refresh of a job panel
 * would run and read the page again every few seconds. Every script that takes nodes from an answer calls this on them first.
 */
export function inert(root) {
  for (const node of root.querySelectorAll('script, noscript')) node.remove();
  return root;
}

/**
 * The ONE place that turns text into nodes (SEC-05): a fragment that the own server wrote (a part that arrives later). The caller has checked that the answer came from this origin. The markup
 * is parsed inertly (a template), and any script or noscript element in it is dropped; the people's own texts in it were encoded by the server's writer.
 */
export function fragment(markup) {
  const template = document.createElement('template');
  template.innerHTML = markup;
  return inert(template.content);
}

let say = null;
/** Says a text in the one polite live region of the page (a region a soft page change took away is made again). */
export function announce(text) {
  if (!say?.isConnected) {
    say = document.createElement('div');
    say.className = 'sr-only';
    say.setAttribute('role', 'status');
    say.setAttribute('aria-live', 'polite');
    document.body.append(say);
  }
  say.textContent = '';
  setTimeout(() => { say.textContent = text; }, 60);
}

let counter = 0;
/** A new id for a node a part makes. */
export const nextId = (prefix) => `${prefix}-${++counter}`;

/** Where this element's room is held: the text of a data- attribute, or '' when the server wrote none. */
export const word = (el, name) => el.dataset[name] || '';

/** A text as a search compares it: without case and without marks ("grun" finds "Grün"). */
export const fold = (text) => String(text).normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();

/**
 * The formatter of a moment as hours, minutes and seconds in the zone the page was written in (data-zone of the element) and the page's language, 24 hour clock. A zone the browser does not know falls back to the
 * browser's own zone and a language it does not know to the browser's own language, each on its own, so one bad value does not lose the other.
 */
export function clockFormat(el) {
  const opts = { hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23' };
  const lang = document.documentElement.lang || undefined;
  const zone = el.dataset.zone || undefined;
  const make = (l, z) => { try { return new Intl.DateTimeFormat(l, z ? { ...opts, timeZone: z } : opts); } catch { return null; } };
  return make(lang, zone) ?? make(lang, undefined) ?? make(undefined, zone) ?? new Intl.DateTimeFormat(undefined, opts);
}

/** A path of this server, from an address the server wrote into an element, as path and query; null for anything else (another origin, "//host", a backslash, no text). */
export const localPath = (p) => {
  if (typeof p !== 'string' || !p.startsWith('/') || p.startsWith('//') || p.includes('\\')) return null;
  const u = new URL(p, location.origin);
  return u.origin === location.origin ? u.pathname + u.search : null;
};

// the header of a get that asks for one part, never of a post
/** How a form is sent, from its attribute: a field named "method" would hide form.method (a form gives its fields as properties). */
export const methodOf = (form) => ((form.getAttribute('method') || 'get').toLowerCase() === 'post' ? 'post' : 'get');

export const PART_ASK = { 'X-Base-Part': '1' };
