// The measure of a dialog (decision 1121): one column with ONE gap between its blocks, nothing cut (a box plus its shadow stays inside the body), no sideways scroll, head and foot in the window at both ends of the scroll,
// the foot in one line. Run in the page; answers a list of { kind, px, text }. The browser test (DialogBrowserTests) wants it empty; the walkthrough names the gaps below 6 px and the cut shadows.
(() => {
  const out = [];
  const name = (e) => e.tagName.toLowerCase() + (e.id ? '#' + e.id : '') + (typeof e.className === 'string' && e.className.trim() ? '.' + e.className.trim().split(/\s+/).slice(0, 3).join('.') : '') + (e.getAttribute('name') ? '[' + e.getAttribute('name') + ']' : '');
  const add = (kind, text, px = 0) => out.push({ kind, px: Math.round(px * 10) / 10, text });
  const inFlow = (e) => { const s = getComputedStyle(e); const r = e.getBoundingClientRect(); return e.checkVisibility() && s.position !== 'absolute' && s.position !== 'fixed' && s.visibility !== 'hidden' && s.display !== 'none' && r.width > 0 && r.height > 0; };
  // what stands in a column: the children, and those of a box that is none (a form, a swapped part)
  const blocks = (box) => [...box.children].flatMap((c) => getComputedStyle(c).display === 'contents' ? blocks(c) : inFlow(c) ? [c] : []);
  const px = (s) => parseFloat(s) || 0;

  const reach = (e) => {
    const all = getComputedStyle(e).boxShadow;
    const m = { left: 0, right: 0, top: 0, bottom: 0 };
    if (all === 'none') return m;
    const layers = []; let depth = 0, from = 0;
    for (let i = 0; i <= all.length; i++) {
      if (all[i] === '(') depth++; else if (all[i] === ')') depth--;
      else if (i === all.length || (all[i] === ',' && !depth)) { layers.push(all.slice(from, i)); from = i + 1; }
    }
    for (const layer of layers) {
      if (/\binset\b/.test(layer) || /(rgba\([^)]*,\s*0\)|\/\s*0\))/.test(layer)) continue;
      const [x = 0, y = 0, blur = 0, spread = 0] = (layer.replace(/[a-z-]+\((?:[^()]|\([^()]*\))*\)|#[0-9a-f]+/gi, '').match(/-?[\d.]+(?=px)/g) || []).map(Number);
      m.left = Math.max(m.left, blur + spread - x); m.right = Math.max(m.right, blur + spread + x);
      m.top = Math.max(m.top, blur + spread - y); m.bottom = Math.max(m.bottom, blur + spread + y);
    }
    return m;
  };

  const sheets = [...document.querySelectorAll('dialog.sheet[open], .quick-sheet:target .qa-card')].filter((s) => s.getBoundingClientRect().height > 0);
  const sheet = sheets.find((s) => s.matches(':modal')) || sheets[sheets.length - 1];
  if (!sheet) return out;
  const body = sheet.querySelector(':scope > .sheet-body');
  if (!body) return out;
  const gap = px(getComputedStyle(sheet).getPropertyValue('--sheet-gap'));
  const asPage = sheet.classList.contains('as-page');
  const sectioned = !!body.querySelector('.filter-sections');
  body.scrollTop = 0; scrollTo(0, 0);
  for (const a of sheet.getAnimations()) if (a.timeline === document.timeline) { try { a.finish(); } catch { /* one that never ends */ } }

  // ---- the one gap ----
  const columns = [body, ...body.querySelectorAll('.card, .fold-body, .fold-quiet-body, .fr-b, .sheet-col, .sheet-cols, .stack, .ts-body, .pf-form')].filter((c) => c.getBoundingClientRect().height > 0 && !(sectioned && c !== body));
  for (const column of columns) {
    const kids = blocks(column).map((e) => ({ e, r: e.getBoundingClientRect() })).sort((a, b) => a.r.top - b.r.top || a.r.left - b.r.left);
    // nothing in a block reaches up into the gap above it (a key of a calendar that touches the words over it)
    for (const { e, r } of kids) {
      const up = [...e.querySelectorAll('button, input, select, textarea, label, p, a')].find((d) => d.checkVisibility() && d.getBoundingClientRect().height > 1 && d.getBoundingClientRect().top < r.top - 1);
      if (up) add('gap', `${name(up)} reaches ${Math.round(r.top - up.getBoundingClientRect().top)} px above its block ${name(e)}`, 0);
    }
    for (let i = 1; i < kids.length; i++) {
      const a = kids[i - 1], b = kids[i];
      const beside = b.r.top < a.r.bottom - 1;
      if (beside && !column.classList.contains('sheet-cols')) continue;
      const between = beside ? b.r.left - a.r.right : b.r.top - a.r.bottom;
      if (Math.abs(between - gap) > 1) add('gap', `${name(a.e)} and ${name(b.e)} in ${name(column)}: ${Math.round(between)} px, the gap is ${gap}`, between);
    }
  }
  // a label to its field and a field to its hint: 6 px
  for (const field of body.querySelectorAll('.field')) {
    if (getComputedStyle(field).flexDirection !== 'column') continue;
    const kids = blocks(field).filter((k) => !k.classList.contains('sr-only')).map((e) => ({ e, r: e.getBoundingClientRect() }));
    for (let i = 1; i < kids.length; i++) {
      const between = kids[i].r.top - kids[i - 1].r.bottom;
      if (between > -1 && Math.abs(between - 6) > 1) add('field', `${name(kids[i - 1].e)} and ${name(kids[i].e)}: ${Math.round(between)} px, not 6`, between);
    }
  }

  // ---- nothing cut: a box plus its shadow stays inside the body (what scrolls away is reached by scrolling) ----
  const box = body.getBoundingClientRect();
  for (const e of body.querySelectorAll('*')) {
    if (!inFlow(e)) continue;
    let held = false;
    for (let p = e.parentElement; p && p !== body; p = p.parentElement) if (getComputedStyle(p).overflowY !== 'visible' || getComputedStyle(p).overflowX !== 'visible') { held = getComputedStyle(p).overflowY === 'auto' || getComputedStyle(p).overflowX === 'auto'; if (held) break; }
    if (held) continue;
    const r = e.getBoundingClientRect(), s = reach(e);
    const top = r.top - box.top + body.scrollTop - s.top, bottom = r.bottom - box.top + body.scrollTop + s.bottom;
    const over = Math.max(box.left - (r.left - s.left), r.right + s.right - box.right, sectioned ? 0 : -top, sectioned ? 0 : bottom - body.scrollHeight);
    if (over > 0.5) add('cut', `${name(e)} is cut by ${Math.round(over)} px`, over);
  }

  // ---- no sideways scroll, the window inside the screen ----
  const at = sheet.getBoundingClientRect();
  if (body.scrollWidth > body.clientWidth + 1) add('sideways', `the body scrolls sideways by ${body.scrollWidth - body.clientWidth} px`);
  if (document.documentElement.scrollWidth > innerWidth + 1) add('sideways', `the page is ${document.documentElement.scrollWidth} px wide in ${innerWidth}`);
  if (at.left < -0.5 || at.right > innerWidth + 0.5) add('sideways', `the dialog leaves the window (${Math.round(at.left)} to ${Math.round(at.right)} of ${innerWidth})`);
  if (!asPage && innerWidth >= 600 && at.height > innerHeight - 47) add('height', `the dialog is ${Math.round(at.height)} px in a window of ${innerHeight}`);

  // ---- head and foot stand still; the foot is one line and covers no field ----
  const head = sheet.querySelector(':scope > .sheet-head'), foot = sheet.querySelector(':scope > .sheet-foot');
  const seen = (e, when) => { const r = e.getBoundingClientRect(); if (r.height > 1 && (r.top < -0.5 || r.bottom > innerHeight + 0.5)) add('frame', `${name(e)} is out of the window ${when} (${Math.round(r.top)} to ${Math.round(r.bottom)})`); };
  for (const when of ['at the top', 'at the end']) {
    if (when === 'at the end') { body.scrollTop = body.scrollHeight; if (asPage) scrollTo(0, document.documentElement.scrollHeight); }
    if (!asPage) { if (head) seen(head, when); if (foot) seen(foot, when); }
    else if (foot && innerWidth < 600 && !sheet.classList.contains('size-s')) seen(foot, when);
  }
  const last = blocks(body).at(-1);
  if (foot && last && !sectioned) {
    const under = last.getBoundingClientRect().bottom - foot.getBoundingClientRect().top;
    if (under > 0.5) add('covered', `${name(last)} lies ${Math.round(under)} px under the foot at the end`, under);
  }
  if (foot) {
    const keys = [...foot.querySelectorAll('.btn')].filter(inFlow).map((k) => k.getBoundingClientRect());
    const middles = keys.map((r) => r.top + r.height / 2);
    if (keys.some((r) => r.width < 32 || r.height < 32)) add('foot', 'a key of the foot is smaller than 32 px');
    if (middles.length > 1 && Math.max(...middles) - Math.min(...middles) > 3) add('foot', 'the keys of the foot stand in more than one line');
    if (keys.some((r) => r.left < at.left - 0.5 || r.right > at.right + 0.5)) add('foot', 'a key of the foot leaves the dialog');
  }
  body.scrollTop = 0; scrollTo(0, 0);
  return out;
})()
