// A page that is shown in a tab of FrameTabs, and the page around it (decision 962). Both come from this server, so the page inside reads the object baseTabs of the page around it; a frame of any other place throws and
// counts as none. baseTabs: { open(href, { another }), start(), close(win), step(dir), attach(win, { front(on), end() }) -> is it in front, line(win, ok) }

/** The page of tabs around this one, or null. */
export function tabHost(win = window) {
  try { return win.parent !== win && win.parent.location.origin === win.location.origin && win.parent.baseTabs ? win.parent.baseTabs : null; } catch { return null; }
}

/** Ctrl+Alt+PageUp and PageDown go through the tabs, also while the page inside keeps all other keys for itself. Returns whether the key was one of them. */
export function tabKey(event, host) {
  if (!host || !event.ctrlKey || !event.altKey || event.shiftKey || (event.key !== 'PageUp' && event.key !== 'PageDown')) return false;
  event.preventDefault();
  event.stopImmediatePropagation();
  host.step(event.key === 'PageDown' ? 1 : -1);
  return true;
}
