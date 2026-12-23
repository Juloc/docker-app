// The order of the phone's Back (decision 851), as one pure function so it is tested alone (tests/Base.Tests/js/phone-back.test.mjs); Switch.js asks it and does what it answers. One press of Back is ONE step:
//   1. 'panel'  a sheet, the notices, the drawer, a folder or a menu is open: it closes;
//   2. 'edit'   the home screen is being edited: the editing ends;
//   3. 'cards'  the open apps (recents) show: they close and the screen before them is back;
//   4. 'page'   an app is in front and the Back button was pressed: the app steps back one page (the browser's history walks the frame back first);
//   5. 'home'   an app is in front and has no page to go back to (or the browser's own Back has brought us here): the home screen shows, the app stays open;
//   6. 'none'   the home screen: nothing to do.
// `page` is true only for the button: the browser's own Back lands here after the frame has used up its pages, so the page step is already done.
export function backStep({ panels = 0, editing = false, mode = '', page = false } = {}) {
  if (panels > 0) return 'panel';
  if (editing) return 'edit';
  if (mode === 'sw-cards' || mode === 'sw-over') return 'cards';
  if (mode === 'sw-app') return page ? 'page' : 'home';
  return 'none';
}

// The open apps (recents), the most recently used first (decision 851): the list the cards, the overview and the Alt strip are made from. `rank` gives a window's recency (the desk's stacking order, which a window gets when it comes to the front);
// the sort is stable, so windows of one rank keep the order they had. Switch.js shows the cards with the oldest at the left, so the newest is at hand.
export function recentsOrder(windows, rank) {
  return [...windows].sort((a, b) => rank(b) - rank(a));
}

// The name of a window's frame (decision 851): the phone shell names the frames it makes 'b-phone-shell', the computer's windows are unnamed. A page in the frame reads its own window.name (Dock.js, the script of the bar itself) and, only with this name, leaves out
// its bottom bar of places, because the shell's three buttons are the navigation; a computer's window, however narrow, keeps its bar. The name stays with the frame through the page's own links.
export const PHONE_FRAME = 'b-phone-shell';
export function frameName(phone) { return phone ? PHONE_FRAME : ''; }
