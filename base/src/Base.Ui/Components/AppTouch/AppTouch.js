// AppTouch (decision 996): an iPhone zooms with two fingers whatever the viewport says, and tells it by its gesture events. They are stopped, except in a part that zooms by itself: one an app marks
// data-zoom, the pages of a document view and the screen of a remote desktop. No other browser has these events (touch-action of AppTouch.css does it there).
const OWN = '[data-zoom], .dv-pages, .desk-screen';
const stop = (e) => { if (!e.target.closest?.(OWN)) e.preventDefault(); };
for (const type of ['gesturestart', 'gesturechange']) document.addEventListener(type, stop, { passive: false });
