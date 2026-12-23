// The list of the settings (or of the administration) on a wide screen (UI-12, decisions 830 and 859): the side menu holds the areas, so the list page itself goes to the first area the person may open. The server cannot know the
// width, so it writes the first area as data-first on the list, and this module, at load, goes there with replace() (Back does not return to the empty list) when the screen is 900 px wide or more (in a window of the desk 640 px, where the side list of SettingsWindow.css begins). A phone, and a page without
// script, keep the list (PAGE-01). It never loops: an area page has no such list, and the address of this page is never the goal.
// The decision is one pure function, run in node by SettingsLayoutTests.
export function settingsFirst(first, wide, here) {
  if (typeof first !== 'string' || first.length === 0 || first.length > 2048 || !wide) return null;
  if (!first.startsWith('/') || first.startsWith('//')) return null;       // a path of this server only
  const path = first.split(/[?#]/)[0];
  return path === here ? null : first;
}

function goFirst() {
  const list = document.querySelector('.area-list[data-first]');
  if (list) {
    const to = settingsFirst(list.dataset.first, matchMedia(document.querySelector('.shell.in-desk > .win-side') ? '(min-width: 640px)' : '(min-width: 900px)').matches, location.pathname);
    if (to) location.replace(to);
  }
}

// node runs this module for the decision alone (no document, and no import of its own, so it can be run as one file)
if (typeof document !== 'undefined') {
  goFirst();
  document.addEventListener('base:page', goFirst);
}
