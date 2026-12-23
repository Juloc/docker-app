// What <b-softnav> decides without touching the page (SoftNav.js). Pure: run in node by SoftNavTests.
const ASSET = /^\/a\/[0-9a-f]{16}\/([A-Za-z0-9._\/-]+\.(?:css|js))$/;
const ACCENT = /^\/accent\/[0-9a-f]{6}\.css$/;

const parsed = (url, base) => { try { return new URL(url, base); } catch { return null; } };

/** The address without its fragment: the content shown is the same for both. '' for a value that is no address. */
export function bare(url) {
  const u = parsed(url);
  if (!u) return '';
  u.hash = '';
  return u.href;
}

/**
 * Whether a navigation of the browser is taken over as a soft page change. `keepOn`: the page has an element that must stay alive and says so now. `softened`: this document has changed its page softly before, so
 * going back or forward between its own entries shows stale content unless it is fetched. `shownUrl`: the address of the content now in the page. `rel` and `target`: of the link or form that started it.
 */
export function takes({ type, canIntercept, hashChange, download, formData, url, pageUrl, shownUrl, sameDocument, rel, target, keepOn, softened }) {
  if (!canIntercept || hashChange || formData) return false;
  if (download !== null && download !== undefined) return false;
  const to = parsed(url), here = parsed(pageUrl);
  if (!to || !here || to.origin !== here.origin) return false;
  if (typeof rel === 'string' && rel.toLowerCase().split(/\s+/).includes('external')) return false;
  if (target && target !== '_self') return false;
  if (type === 'traverse') return (keepOn || softened) && bare(url) !== bare(shownUrl);
  if (type !== 'push' && type !== 'replace') return false;
  return !!keepOn && !sameDocument;       // history.pushState and replaceState are the page's own doing
}

/** Whether the answer may replace the page: html of this origin, a good page or a page that says what was wrong (2xx, 4xx). */
export function good({ status, type, answerUrl, pageUrl }) {
  if (!((status >= 200 && status < 300) || (status >= 400 && status < 500))) return false;
  if (typeof type !== 'string' || !type.toLowerCase().startsWith('text/html')) return false;
  const a = parsed(answerUrl), p = parsed(pageUrl);
  return !!a && !!p && a.origin === p.origin;
}

/**
 * What the new head names that this document lacks, and whether the server was updated: `current` and `next` are the addresses of the stylesheets and module scripts of both. A file of the own assets that has
 * the same path and another hash means a new build: only a plain load gets a page whose files fit together.
 */
export function assetPlan(current, next) {
  const hashed = new Map();
  for (const href of current) { const m = ASSET.exec(href); if (m) hashed.set(m[1], href); }
  const have = new Set(current);
  const plan = { stale: false, styles: [], scripts: [] };
  for (const href of next) {
    const m = ASSET.exec(href);
    if (!m && !ACCENT.test(href)) continue;       // only files of this server's own are ever linked
    if (m && hashed.has(m[1]) && hashed.get(m[1]) !== href) plan.stale = true;
    if (have.has(href)) continue;
    if (href.endsWith('.js')) plan.scripts.push(href); else plan.styles.push(href);
  }
  return plan;
}

/** Whether a stylesheet belongs to one page or one person only (a page's own file, the person's colour): it is off while a page that does not name it is shown. */
export function ownStyle(href) {
  const m = ASSET.exec(href);
  return m ? m[1].startsWith('p/') : ACCENT.test(href);
}

/** The address to show after a redirect (the fragment asked for stays when the server named none), or null when the answer came from the address asked. */
export function finalUrl(answerUrl, askedUrl) {
  const a = parsed(answerUrl), q = parsed(askedUrl);
  if (!a || !q || bare(a.href) === bare(q.href)) return null;
  if (!a.hash) a.hash = q.hash;
  return a.href;
}
