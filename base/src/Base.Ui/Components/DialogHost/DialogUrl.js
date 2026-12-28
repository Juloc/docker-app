// The address a dialog may be fetched from (decision 483, SEC-05): the page's own origin only, over http or https. Anything else (another origin, a script: or data: address, a
// protocol-relative address that names another host) is null, and the link is then followed as a plain link. Returns path and query, nothing else. Pure: run in node by DialogHostTests.
export function dialogUrl(href, base) {
  if (typeof href !== 'string' || href.length === 0 || href.length > 2048) return null;
  try {
    const here = new URL(base);
    const url = new URL(href, here);
    if (url.protocol !== 'http:' && url.protocol !== 'https:') return null;
    if (url.origin !== here.origin) return null;
    return url.pathname + url.search;
  } catch { return null; }
}

/** Whether an address (path and query, as dialogUrl gives it) is one of the dialog pages (the patterns of dialog-pages.js). */
export const isDialogPage = (address, patterns) => { const path = address.split(/[?#]/)[0]; return patterns.some((p) => new RegExp(p, 'i').test(path)); };
