// What <b-swap> decides without touching the page (decision 731). Pure: run in node by SwapTests.
const NAME = /^[a-z0-9._-]{1,40}$/;
const MAX = 20;

/** The part names of a data-parts value: valid ones only, once each, at most 20, in the order written. */
export function partNames(value) {
  if (typeof value !== 'string') return [];
  const names = [];
  for (const name of value.split(/\s+/)) if (NAME.test(name) && !names.includes(name) && names.length < MAX) names.push(name);
  return names;
}

/** Whether the answer of the post may be read as a page of this server: html, of this origin, of ANY status (a 4xx page with the field errors is swapped like a good one). Whether it carries the parts is decided when they are looked for. */
export function swappable({ type, answerUrl, pageUrl }) {
  if (typeof type !== 'string' || !type.includes('text/html')) return false;
  try { return new URL(answerUrl).origin === new URL(pageUrl).origin; } catch { return false; }
}

/**
 * What to do when the swap cannot go on. Before the request is made (nothing was sent) the form may be sent the plain way. Once fetch was called the post may have reached the server (a redirect that
 * was blocked, a connection that dropped after sending), so the form is NEVER sent again: the current page is opened with a get and the person sees whether the post went through.
 */
export function fallback({ sent }) { return sent ? 'reload' : 'submit'; }

/** The address to put into the history after a good swap: the answer's path and query when it is the page's own path and only the query differs (a redirect to ?added=3), else null. The page's fragment stays. */
export function replaceTarget(answerUrl, pageUrl) {
  try {
    const a = new URL(answerUrl), p = new URL(pageUrl);
    if (a.origin !== p.origin || a.pathname !== p.pathname || a.search === p.search) return null;
    return a.pathname + a.search + p.hash;
  } catch { return null; }
}

/** The page a post led to when it is another page than the one shown (a redirect to another path of this server that answered well), else null. */
export function ledTo({ redirected, ok, answerUrl, pageUrl }) {
  if (!redirected || !ok) return null;
  try {
    const a = new URL(answerUrl), p = new URL(pageUrl);
    return a.origin === p.origin && a.pathname !== p.pathname ? a.href : null;
  } catch { return null; }
}

/** Whether the form may be posted in the background at all: a post to this origin that a script can send as it stands (no file inside). */
export function postable({ method, action, pageUrl, enctype, hasFile }) {
  if (String(method).toLowerCase() !== 'post' || hasFile) return false;
  if (enctype && enctype !== 'application/x-www-form-urlencoded') return false;
  try { return new URL(action, pageUrl).origin === new URL(pageUrl).origin; } catch { return false; }
}

/** The way from a part down to a node inside it: the index of each step among its siblings (empty: the part itself). Null when the node is not inside. */
export function pathTo(root, node) {
  const path = [];
  for (let n = node; n !== root; n = n.parentNode) {
    if (!n || !n.parentNode) return null;
    path.push(Array.prototype.indexOf.call(n.parentNode.childNodes, n));
  }
  return path.reverse();
}

/** The node at the end of such a way in another tree, or null when the new part has no such place. */
export function nodeAt(root, path) {
  let n = root;
  for (const i of path) {
    n = n.childNodes && n.childNodes[i];
    if (!n) return null;
  }
  return n;
}
