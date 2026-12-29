// <b-jobkey>: a key that starts a job and shows it in itself (decision 995, PAGE-01, SEC-04). The server wrote a POST form that works without script. With script a press posts the form's own body with its token to this origin, the
// answer is read as a page (as Swap.js does), and the key with this id and the named parts take over what the server wrote; only attributes, class names and texts of the nodes that are there are written. While the job is not over the key asks
// its source when the stream names its region, and every second only while the stream is lost or there is none; one request per source address at a time, whatever the number of keys. A server that is away is asked again quietly.
import { styled, inert, methodOf } from './dom.js';
import { subscribe } from './stream.js';
import { swapIn, syncBadges, showToast } from './Swap.js';
import { postable, swappable, partNames } from './SwapPlan.js';
import { POLL_MS, GONE_AFTER_MS, asks, pressable, active, retryMs, announces, ended } from './JobKeyPlan.js';

const keys = new Set();
const lost = new Set();                // stream addresses that do not answer now
const sources = new Map();             // address -> { failures, since, next, running }
let clock = null;

const local = (p) => {
  try { const u = new URL(p, location.href); return u.origin === location.origin ? u : null; } catch { return null; }
};

// A page's bar writes one job's key once per place (decision 1027): copies with ids of their own and data-job naming the job. An answer that writes the job's one plain key (a part at data-source) is put on as the copy it is for:
// its id, data-job and the classes of its place stay, the classes of the state come from the answer.
const STATE = /^(dial-p|jk-unknown)/;
function asCopy(fresh, old) {
  const next = document.importNode(fresh, true);
  next.id = old.id;
  next.setAttribute('data-job', old.dataset.job);
  next.className = old.className;
  for (const part of ['.jk-key', '.jk-link']) {
    const to = next.querySelector(part), from = old.querySelector(part);
    if (to && from) to.className = [...[...from.classList].filter((c) => !STATE.test(c)), ...[...to.classList].filter((c) => STATE.test(c))].join(' ');
  }
  const say = next.querySelector('.jk-say'), was = old.querySelector('.jk-say');
  if (say && was?.id) {
    say.id = was.id;
    const key = next.querySelector('.jk-key');
    if (key?.hasAttribute('aria-describedby')) key.setAttribute('aria-describedby', was.id);
  }
  return next;
}

// only attributes, texts and class names: the server writes the same nodes for every state
function sync(old, next) {
  for (const name of old.getAttributeNames()) if (!next.hasAttribute(name)) old.removeAttribute(name);
  for (const name of next.getAttributeNames()) if (old.getAttribute(name) !== next.getAttribute(name)) old.setAttribute(name, next.getAttribute(name));
  if (old.classList.contains('jk-live')) return;          // what was said stays said
  const a = old.childNodes, b = next.childNodes;
  if (a.length !== b.length || [...a].some((n, i) => n.nodeName !== b[i].nodeName)) { old.replaceChildren(...[...b].map((n) => document.importNode(n, true))); return; }
  a.forEach((n, i) => {
    if (n.nodeType === 1) sync(n, b[i]);
    else if (n.data !== b[i].data) n.data = b[i].data;
  });
}

// a part that says nothing new stays as it is: it is not swapped under the person
function changed(doc, names) {
  return names.filter((name) => {
    const fresh = doc.querySelector(`[data-swap="${name}"]`), old = document.querySelector(`[data-swap="${name}"]`);
    if (!fresh || !old) return false;
    const copy = old.cloneNode(true);
    for (const said of copy.querySelectorAll('.jk-live')) said.textContent = '';
    return !inert(copy).isEqualNode(fresh);      // as the answer: without what stands for a browser without script
  });
}

// the keys of the answer first (in place), then the parts that differ
function takeOver(doc, names) {
  for (const fresh of doc.querySelectorAll('b-jobkey[id]')) {
    const own = document.getElementById(fresh.id);
    const all = own ? [own] : [...document.querySelectorAll('b-jobkey[data-job]')].filter((k) => k.dataset.job === fresh.id);
    // of several copies one reads the page again when the job ends
    all.forEach((old, i) => { if (old instanceof BJobKey && !old.posting) old.take(fresh, !names && i === 0); });
  }
  const parts = changed(doc, names ?? [...doc.querySelectorAll('[data-swap]')].map((n) => n.getAttribute('data-swap')).filter((n) => partNames(n).length));
  if (parts.length) swapIn(doc, parts, document.body, undefined, !!names);      // the body, not the key: a sheet around the key stays open
  else if (names) showToast(doc);                                              // nothing on the page differs: what the server said about the press is said all the same
}

async function read(url, headers) {
  const answer = await fetch(url, { credentials: 'same-origin', cache: 'no-store', headers: { Accept: 'text/html', ...headers }, signal: AbortSignal.timeout(20000) });
  if (!answer.ok) throw new Error('status ' + answer.status);
  if (!swappable({ type: answer.headers.get('Content-Type') || '', answerUrl: answer.url, pageUrl: location.href })) throw new Error('not a page of this server');
  await styled(answer);
  return page(await answer.text());
}

// no script and no noscript of an answer ever comes into the page (dom.js)
const page = (markup) => inert(new DOMParser().parseFromString(markup, 'text/html'));

// one news reaches every key of the page at once: they make ONE request
function ask(address) {
  let s = sources.get(address);
  if (!s) sources.set(address, (s = { failures: 0, since: 0, next: 0, running: false, again: false, queued: false }));
  if (s.queued) return;
  s.queued = true;
  queueMicrotask(() => { s.queued = false; get(address, s); });
}

function get(address, s) {
  if (s.running) { s.again = true; return; }
  const url = local(address);
  if (!url) return;
  s.running = true;
  read(url, { 'X-Base-Part': '1' })
    .then((doc) => { s.failures = 0; s.since = 0; s.next = Date.now() + POLL_MS; gone(address, false); takeOver(doc, null); })
    .catch(() => {
      s.failures += 1;
      s.since ||= Date.now();
      const awayMs = Date.now() - s.since;
      s.next = Date.now() + retryMs(s.failures, { hidden: document.hidden, awayMs });
      if (awayMs >= GONE_AFTER_MS) gone(address, true);
    })
    .finally(() => { s.running = false; if (s.again && !s.failures) { s.again = false; ask(address); } wake(); });
}

// one clock for all keys, running only while one of them has to ask
function wake() {
  if (clock || !due().size) return;
  clock = setTimeout(() => {
    clock = null;
    for (const address of due()) if ((sources.get(address)?.next ?? 0) <= Date.now()) ask(address);
    wake();
  }, POLL_MS);
}

// without a stream that answers, and also after an ask that got no answer: the news that would ask again may never come
const due = () => new Set([...keys].filter((k) => k.asks() || (k.dataset.source && active(k.dataset.state) && sources.get(k.dataset.source)?.failures)).map((k) => k.dataset.source));

function gone(address, on) {
  for (const key of keys) if (key.dataset.source === address) key.gone(on);
}

document.addEventListener('visibilitychange', () => {
  if (document.hidden) return;
  for (const address of new Set([...keys].filter((k) => k.asks()).map((k) => k.dataset.source))) ask(address);
});

class BJobKey extends HTMLElement {
  #offs = [];
  posting = false;
  #following = false;

  connectedCallback() {
    keys.add(this);
    this.addEventListener('submit', this.#press);
    const { source, stream, region } = this.dataset;
    if (source && stream && region) {
      this.#offs = [
        subscribe(stream, 'region', (data) => { if (String(data).trim() === region) ask(source); }),
        subscribe(stream, 'error', () => { lost.add(stream); wake(); }),
        subscribe(stream, 'open', () => { lost.delete(stream); if (active(this.dataset.state)) ask(source); }),      // what was missed while it was away
      ];
      if (active(this.dataset.state)) ask(source);        // what moved between the page's writing and now
    }
    wake();
  }

  disconnectedCallback() {
    keys.delete(this);
    this.removeEventListener('submit', this.#press);
    for (const off of this.#offs) off();
    this.#offs = [];
  }

  asks() { const { state, source, stream } = this.dataset; return asks({ state, source, stream, lost: lost.has(stream) }); }

  /** Takes over the key as the server wrote it now. */
  take(fresh, refresh = true) {
    const was = this.dataset.state;
    if (this.dataset.job && !fresh.getAttribute('data-job')) fresh = asCopy(fresh, this);
    sync(this, fresh);
    const now = this.dataset.state;
    this.#say(was, now);
    // a job that ended by itself: the parts and the counts of the page are read once
    if (refresh && ended(was, now) && this.dataset.parts) this.follow(location.href);
    wake();
  }

  gone(on) {
    this.classList.toggle('jk-gone', on && active(this.dataset.state));
    const say = this.querySelector('.jk-say');
    if (say && active(this.dataset.state)) say.textContent = on ? this.dataset.tLost : '';
  }

  #say(was, now) {
    if (!announces(was, now)) return;
    const words = this.querySelector(`.jk-key .jk-${now} .jk-text`)?.textContent;
    const live = this.querySelector('.jk-live');
    if (live && words) live.textContent = `${this.dataset.tName}: ${words}`;
  }

  #starting() {
    const was = this.dataset.state;
    this.dataset.state = 'starting';
    const key = this.querySelector('.jk-key');
    key?.setAttribute('aria-disabled', 'true');
    this.#say(was, 'starting');
  }

  #press = (event) => {
    const form = event.target;
    if (event.defaultPrevented || !(form instanceof HTMLFormElement)) return;
    if (this.posting || !pressable(this.dataset.state)) { event.preventDefault(); return; }
    if (typeof DOMParser !== 'function' || !postable({ method: methodOf(form), action: form.getAttribute('action') || '', pageUrl: location.href, enctype: form.enctype, hasFile: false })) return;
    event.preventDefault();
    this.#post(form, event.submitter);
  };

  async #post(form, submitter) {
    let url, body;
    try {
      url = new URL(form.getAttribute('action') || '', location.href);
      body = new URLSearchParams(new FormData(form, submitter ?? undefined));
    } catch { form.submit(); return; }      // nothing was sent: the plain way
    this.posting = true;
    this.#starting();
    let doc = null;
    try {
      const answer = await fetch(url, { method: 'POST', body, credentials: 'same-origin', headers: { Accept: 'text/html' } });
      await styled(answer);
      if (swappable({ type: answer.headers.get('Content-Type') || '', answerUrl: answer.url, pageUrl: location.href })) doc = page(await answer.text());
    } catch { /* it may have reached the server: never send it again, look how the job stands */ }
    this.posting = false;
    if (doc && this.#takePage(doc)) return;
    this.follow(location.href);
  }

  // <here>: the page is the one shown. It may have no key any more (the job ended and a plain link stands there): its named parts and counts are taken over all the same, else they would go on saying "working"
  #takePage(doc, here = true) {
    const fresh = this.id ? doc.getElementById(this.id) ?? (this.dataset.job ? doc.getElementById(this.dataset.job) : null) : null;
    if (!fresh && !(here && partNames(this.dataset.parts).length)) return false;
    if (fresh) this.take(fresh, false);
    takeOver(doc, partNames(this.dataset.parts));
    syncBadges(doc);                                       // the counts of the menu, also when no part changed
    if (fresh && this.dataset.source && active(this.dataset.state)) ask(this.dataset.source);
    return true;
  }

  /** Reads a page of this server and takes this key and its parts from it (after the post of a confirm dialog, or when the job ended); asked again quietly while the server is away. */
  async follow(address) {
    if (this.#following) return;
    this.#following = true;
    const url = local(address);
    const since = Date.now();
    for (let failures = 1; url && this.isConnected; failures++) {
      try {
        const doc = await read(url, {});
        if (!this.#takePage(doc, url.href === location.href) && url.href !== location.href) { const here = await read(new URL(location.href), {}); this.#takePage(here); }
        break;
      } catch {
        const awayMs = Date.now() - since;
        if (awayMs >= GONE_AFTER_MS) this.gone(true);
        await new Promise((r) => setTimeout(r, retryMs(failures, { hidden: document.hidden, awayMs })));
      }
    }
    this.#following = false;
  }
}

customElements.define('b-jobkey', BJobKey);
