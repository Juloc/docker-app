// The settings page on a wide screen (UI-12, decision 830): with SettingsBeside the list of areas stands beside a section, so the page of the list alone shows its first area instead. The server cannot know the
// width, so it writes the first area the person may open as data-first on the list's layout, and this module, at load, goes there with replace() (Back does not return to the empty list) when the screen is
// 900 px wide or more. A phone, and a page without script, keep the list (PAGE-01). It never loops: an area page is not the settings page (it has no data-first), and the address of this page is never the goal.
// The decision is one pure function, run in node by SettingsLayoutTests.
export function settingsFirst(first, wide, here) {
  if (typeof first !== 'string' || first.length === 0 || first.length > 2048 || !wide) return null;
  if (!first.startsWith('/') || first.startsWith('//')) return null;       // a path of this server only
  const path = first.split(/[?#]/)[0];
  return path === here ? null : first;
}

if (typeof document !== 'undefined') {
  const layout = document.querySelector('.settings-layout[data-first]:not(.has-section)');
  if (layout) {
    const to = settingsFirst(layout.dataset.first, matchMedia('(min-width: 900px)').matches, location.pathname);
    if (to) location.replace(to);
  }
}
