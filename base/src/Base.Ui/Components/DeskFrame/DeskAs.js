// A desk with several accounts (decision 1156) names the person it opens an app for: desk_as, only on the addresses of its apps' origins. The one place that adds it: the desk's windows call deskAs(), a link that
// leads the browser away is rewritten for that one press. An app then ends a session of anybody else. The word is no secret and, without the desk's mark, nothing is added.
export function deskAs(address) {
  const desk = document.querySelector('[data-desk-as]');
  if (!desk || !address) return address;
  let url;
  try { url = new URL(address, location.href); } catch { return address; }
  if (url.origin === location.origin || !desk.dataset.deskApps.split(' ').includes(url.origin) || url.searchParams.has('desk_as')) return address;
  url.search += (url.search ? '&' : '?') + 'desk_as=' + encodeURIComponent(desk.dataset.deskAs);
  return url.href;
}

// last in line (the desk's own handlers have taken what opens as a window), and the link is put back at once: nothing of the word stays in the page or in the saved layout
function leave(e) {
  const link = !e.defaultPrevented && e.target instanceof Element ? e.target.closest('a[href]') : null;
  if (!link) return;
  const was = link.getAttribute('href'), to = deskAs(was);
  if (to === was) return;
  link.setAttribute('href', to);
  setTimeout(() => link.setAttribute('href', was));
}
addEventListener('click', leave);
addEventListener('auxclick', leave);
