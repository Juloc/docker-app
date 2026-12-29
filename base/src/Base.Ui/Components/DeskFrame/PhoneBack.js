// The order of the phone's Back (decision 851), as one pure function so it is tested alone (tests/Base.Tests/js/phone-back.test.mjs); Switch.js asks it and does what it answers. One press of Back is ONE step:
//   1. 'panel'  a sheet, the notices, the drawer, a folder or a menu is open: it closes;
//   2. 'edit'   the home screen is being edited: the editing ends;
//   3. 'cards'  the open apps (recents) show: they close and the screen before them is back;
//   4. 'page'   an app is in front and the Back button was pressed: the app steps back one level (see pageStep);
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

// What the 'page' step does (decision 1135). The frame's own history is not enough: after a reload of the desk (decision 1132) it has none, and the first press did nothing. So the page is asked: `can` is what it last said
// ({t: "base.desk.back", can}, Return.js). 'ask' it takes its own way back, as its back arrow does; 'home' it has none, or the window has no frame; 'history' it never said anything (no base in it): the browser's history, as before.
export function pageStep({ framed = false, can } = {}) {
  if (!framed || can === false) return 'home';
  return can === true ? 'ask' : 'history';
}

// The open apps (recents), the most recently used first (decision 851): the list the cards, the overview and the Alt strip are made from. `rank` gives a window's recency (the desk's stacking order, which a window gets when it comes to the front);
// the sort is stable, so windows of one rank keep the order they had. Switch.js shows the cards with the oldest at the left, so the newest is at hand.
export function recentsOrder(windows, rank) {
  return [...windows].sort((a, b) => rank(b) - rank(a));
}

// The name of a window's frame (decision 851): the phone shell names the frames it makes 'b-phone-shell', the computer's windows are unnamed. `baseDesk.open` (Kit/dock.js) reads it: a phone shows one screen, so the page follows its own link
// instead of asking for a second window. It hides nothing: an app keeps its bar of places at every width (decision 1077).
export const PHONE_FRAME = 'b-phone-shell';
export function frameName(phone) { return phone ? PHONE_FRAME : ''; }
