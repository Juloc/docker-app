// The measure of MOBILE-02 for a board of cards: no text covers another, leaves its card or its box, lies under a key or is cut without saying so. Run in the page; answers the problems as a list of lines.
(() => {
  const d = document.documentElement, W = d.clientWidth, out = [], seen = new Set();
  const name = (e) => e.tagName.toLowerCase() + (typeof e.className === 'string' && e.className.trim() ? '.' + e.className.trim().split(/\s+/).join('.') : '');
  const short = (t) => t.trim().replace(/\s+/g, ' ').slice(0, 40);
  const top = [...document.querySelectorAll('dialog[open]')].pop() || null;
  const cardOf = (e) => e.closest('.wb-card');
  const cardName = (c) => !c ? (top ? 'window' : 'page') : 'card ' + (c.getAttribute('aria-label') || c.querySelector('h2, .number-label, a > span')?.textContent.trim().slice(0, 30) || [...c.parentElement.children].indexOf(c));
  // what stays over the page while it scrolls is a layer of its own: it is not compared with what scrolls under it
  const layer = (e) => { for (let p = e; p && p !== document.body; p = p.parentElement) { const pos = getComputedStyle(p).position; if (pos === 'fixed' || pos === 'sticky' || p.tagName === 'DIALOG' || p.matches('[popover]')) return p; } return null; };
  // words kept for a screen reader only: a box of one pixel, or clipped to nothing
  const unseen = (e) => { for (let p = e; p && p !== document.body; p = p.parentElement) { const cs = getComputedStyle(p); if (cs.clipPath === 'inset(50%)' || (cs.position === 'absolute' && p.offsetWidth <= 1)) return true; } return false; };
  const visible = (e) => !unseen(e) && e.checkVisibility({ opacityProperty: true, visibilityProperty: true }) && !e.closest('.sr-only, template, [hidden], .menu, [popover]:not(:popover-open), details:not([open]) > :not(summary)') && (!top || top.contains(e));
  const report = (card, what) => { const line = cardName(card) + ': ' + what; if (!seen.has(line)) { seen.add(line); out.push(line); } };
  // the part of a rectangle that is shown; `cut` names the box that hides the rest, `said` whether an ellipsis says it (or the rest can be scrolled to)
  const shown = (e, q) => {
    let [l, t, r, b] = [q.left, q.top, q.right, q.bottom], cut = null;
    for (let p = e; p && p !== document.body; p = p.parentElement) {
      const cs = getComputedStyle(p);
      if (cs.position === 'fixed') break;
      const x = cs.overflowX, y = cs.overflowY;
      if (x === 'visible' && y === 'visible' && cs.clipPath === 'none') continue;
      if (p.tagName.toLowerCase() === 'svg') continue;
      const c = p.getBoundingClientRect();
      const dots = cs.textOverflow === 'ellipsis' || cs.webkitLineClamp !== 'none';
      if (x !== 'visible') { if ((l < c.left - 1.5 || r > c.right + 1.5) && (x === 'hidden' || x === 'clip') && !dots) cut = cut || p; l = Math.max(l, c.left); r = Math.min(r, c.right); }
      if (y !== 'visible') { if ((t < c.top - 3 || b > c.bottom + 3) && (y === 'hidden' || y === 'clip') && !dots) cut = cut || p; t = Math.max(t, c.top); b = Math.min(b, c.bottom); }
    }
    return { left: l, top: t, right: r, bottom: b, cut };
  };
  const texts = [];
  const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  for (let n = walker.nextNode(); n; n = walker.nextNode()) {
    const e = n.parentElement;
    if (!n.data.trim() || !e || ['SCRIPT', 'STYLE', 'OPTION', 'TITLE', 'title', 'desc'].includes(e.tagName) || !visible(e)) continue;
    const range = document.createRange();
    range.setStart(n, n.data.length - n.data.trimStart().length); range.setEnd(n, n.data.trimEnd().length);
    const card = cardOf(e), words = short(n.data), own = layer(e);
    let size = parseFloat(getComputedStyle(e).fontSize);
    const svg = e.closest('svg');
    if (svg && e.getScreenCTM) { const m = e.getScreenCTM(); if (m) size *= Math.hypot(m.a, m.b); }
    // a number is never broken into two lines
    if (/^[\s\u2212+-]*\d[\d.,\u00a0 ]*\s?[\u20ac$%]?$/.test(n.data) && range.getClientRects().length > 1) report(card, 'a number is broken: "' + words + '"');
    for (const q of range.getClientRects()) {
      if (q.width < 1 || q.height < 1) continue;
      const s = shown(e, q);
      if (s.cut) report(card, 'cut without dots: "' + words + '" by ' + name(s.cut));
      if (s.right - s.left < 1 || s.bottom - s.top < 1) continue;
      // the frame's own names under its tabs are not a card's words
      if (size < 11.9 && (card || top)) report(card, 'under 12 px (' + size.toFixed(1) + '): "' + words + '"');
      texts.push({ e, n, card, layer: own, words, l: s.left, t: s.top, r: s.right, b: s.bottom });
      if (s.right > W + 1 || s.left < -1) report(card, 'outside the window: "' + words + '" (' + name(e) + ')');
      const box = e.closest('.wb-card, .sp-tray li, .sp-tiles a, a.btn, .btn, .chip, label > span, .card, dialog');
      // what a box places outside itself on purpose (a heading over its card) has to stay in the card only
      let placed = false; for (let p = e; p && p !== box; p = p.parentElement) if (getComputedStyle(p).position === 'absolute') placed = true;
      if (box && !(placed && box !== card)) { const c = box.getBoundingClientRect(); const m = Math.max(s.right - c.right, c.left - s.left, s.bottom - c.bottom, c.top - s.top); if (m > 1.5) report(card, 'leaves ' + name(box) + ' by ' + Math.round(m) + ': "' + words + '" (' + name(e) + ')'); }
      if (card && box !== card) { const c = card.getBoundingClientRect(); const m = Math.max(s.right - c.right, c.left - s.left, s.bottom - c.bottom, c.top - s.top); if (m > 1.5) report(card, 'leaves its card by ' + Math.round(m) + ': "' + words + '"'); }
    }
  }
  const over = (a, b) => Math.min(a.r, b.r) - Math.max(a.l, b.l) > 1.5 && Math.min(a.b, b.b) - Math.max(a.t, b.t) > 2.5;
  for (let i = 0; i < texts.length; i++) for (let j = i + 1; j < texts.length; j++) {
    const a = texts[i], b = texts[j];
    if (a.n === b.n || a.layer !== b.layer || !over(a, b)) continue;
    report(a.card || b.card, 'covers: "' + a.words + '" (' + name(a.e) + ') and "' + b.words + '" (' + name(b.e) + ')');
  }
  // a key never lies on a text that is not its own
  for (const k of document.body.querySelectorAll('button, a.btn, .btn, .wb-key, input:not([type=hidden]), select')) {
    if (!visible(k)) continue;
    const q = k.getBoundingClientRect(); if (q.width < 4 || q.height < 4) continue;
    const s = shown(k.parentElement, q), own = layer(k), box = { l: s.left, t: s.top, r: s.right, b: s.bottom };
    for (const x of texts) if (!k.contains(x.e) && x.layer === own && over(box, x) && !(k.tagName === 'INPUT' && k.closest('label')?.contains(x.e))) report(x.card, 'a key lies on "' + x.words + '": ' + name(k) + (k.getAttribute('aria-label') ? ' "' + short(k.getAttribute('aria-label')) + '"' : ''));
  }
  if (d.scrollWidth > W + 1) report(null, 'the page scrolls sideways: ' + d.scrollWidth + ' in ' + W);
  return out;
})()
