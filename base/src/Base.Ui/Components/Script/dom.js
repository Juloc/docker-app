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

/** An icon of the sprite: the address of the file and the pack come from the element's data- attributes (written by the server, as it writes every icon). */
export function icon(host, name) {
  const svg = document.createElementNS(SVG, 'svg');
  const filled = host.dataset.pack === 'filled';
  svg.setAttribute('class', filled ? 'icon filled' : 'icon');
  svg.setAttribute('aria-hidden', 'true');
  svg.setAttribute('focusable', 'false');
  const use = document.createElementNS(SVG, 'use');
  use.setAttribute('href', host.dataset.icons + '#' + name + (filled ? '-filled' : ''));
  svg.append(use);
  return svg;
}

/**
 * The ONE place that turns text into nodes (SEC-05): a fragment that the own server wrote (a part that arrives later). The caller has checked that the answer came from this origin. The markup
 * is parsed inertly (a template), and any script element in it is dropped; the people's own texts in it were encoded by the server's writer.
 */
export function fragment(markup) {
  const template = document.createElement('template');
  template.innerHTML = markup;
  for (const script of template.content.querySelectorAll('script')) script.remove();
  return template.content;
}

let counter = 0;
/** A new id for a node a part makes. */
export const nextId = (prefix) => `${prefix}-${++counter}`;

/** Where this element's room is held: the text of a data- attribute, or '' when the server wrote none. */
export const word = (el, name) => el.dataset[name] || '';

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
