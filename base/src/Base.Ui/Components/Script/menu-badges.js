// The counts on the links of the menu (Notify.js takes them over from the base's part on every page of a person, Swap.js from the answer of a form). Its own small module, so a page without swaps loads no swap code (decision 1085).
// the badges of the menu from the base's part (decision 1040, Notify.js): one element per place this person may open, empty when it has none. A link shows the badge of where it leads, unless an element inside it names another (data-badge-of, empty for none); the link to the administration has none;
// a place the answer does not name stays as it is, and so does one whose badge the page gave itself (`own`: PageBody.Badge wins)
export function syncMenuBadges(next, own) {
  const fresh = new Map([...next.querySelectorAll('[data-place]')].map((place) => [place.dataset.place, place.querySelector('.nav-badge')]));
  for (const link of document.querySelectorAll('nav a[data-nav]:not(.nav-admin)')) {
    const key = link.querySelector('[data-badge-of]')?.dataset.badgeOf ?? link.dataset.nav;
    if (fresh.has(key) && !own.has(key.replace(/^head:/, ''))) putBadge(link, fresh.get(key));
  }
  // on a phone the administration and the settings are lines of the profile's menu, and their sum stands on the picture that opens it
  for (const sum of next.querySelectorAll('[data-alarm]')) {
    if (sum.dataset.of.split(' ').some((place) => own.has(place))) continue;
    // the picture has no mark of its own: it shows the sum only where the menu has those lines
    const name = sum.dataset.alarm;
    const targets = name !== 'both' ? `[data-alarm="${name}"]` : document.querySelector('a[data-alarm]') ? '[data-profile="avatar"]' : null;
    if (targets) for (const target of document.querySelectorAll(targets)) putBadge(target, sum.querySelector('.nav-badge'));
  }
}

// one link's badge: the same stays untouched, none takes the old one away, a new one stands where the frame writes it (in the pill of a tab, before the arrow of an area)
export function putBadge(link, now) {
  const was = link.querySelector('.nav-badge:not(.bell-count)');      // the picture's number of notifications is not a badge of the menu
  if (!now) { was?.remove(); return; }
  if (was?.isEqualNode(now)) return;
  const badge = document.importNode(now, true);
  if (was) was.replaceWith(badge);
  else if (link.classList.contains('nav-area')) link.insertBefore(badge, link.lastElementChild);
  else (link.querySelector('.tab-pill') ?? link).append(badge);
}
