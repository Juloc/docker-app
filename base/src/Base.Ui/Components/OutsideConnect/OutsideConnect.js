// <b-outwindow> and <b-outdone>: connecting an outside account in a window of its own (decision 1054, CODE-06).
// A provider such as Google is never shown in a frame, and an installed app that leaves its address is kept in a browser frame by Android. So, only in a frame or an installed app, a press opens a window,
// the form goes there with window=1, and that window ends on /outside/window. That page says one fixed word on a channel of this origin; the waiting page answers that it has it (so the window may close)
// and goes to the address the SERVER wrote into this part, with that word. A message never carries an address. Without script, or in a browser tab, the form posts as ever.
const WORDS = ['ready', 'denied', 'failed', 'noclient', 'allowed'];
const TAKEN = 'taken';
const BEGUN = 'begun';          // another page of this app started a connect: whoever waited before waits no more
const channelName = (outside) => 'b-outside-' + outside;
const needsWindow = () => window.top !== window
  || ['standalone', 'minimal-ui', 'fullscreen'].some((m) => matchMedia(`(display-mode: ${m})`).matches) || navigator.standalone === true;

class BOutWindow extends HTMLElement {
  connectedCallback() {
    if (!needsWindow()) return;
    const form = this.querySelector('form');
    if (!form) return;
    let channel = null;
    form.addEventListener('submit', () => {
      const name = 'base-outside-' + this.dataset.outside;
      // opened by script, so the page at its end may close it
      const opened = window.open('about:blank', name);
      const field = document.createElement('input');
      field.type = 'hidden';
      field.name = 'window';
      field.value = '1';
      form.append(field);
      form.target = opened ? name : '_blank';
      // the form is sent after this handler; then the page is as before
      setTimeout(() => { field.remove(); form.removeAttribute('target'); });
      if (channel) { channel.postMessage(BEGUN); return; }
      try {
        channel = new BroadcastChannel(channelName(this.dataset.outside));
        channel.postMessage(BEGUN);
        channel.addEventListener('message', (m) => {
          if (m.data === BEGUN) { channel.close(); channel = null; return; }
          if (!WORDS.includes(m.data)) return;
          channel.postMessage(TAKEN);
          channel.close();
          location.assign(this.dataset.go + '&result=' + m.data);
        });
      } catch { /* no channel: the window stays and links on itself */ }
    });
  }
}

class BOutDone extends HTMLElement {
  connectedCallback() {
    const word = this.dataset.result;
    if (!WORDS.includes(word)) return;
    try {
      const channel = new BroadcastChannel(channelName(this.dataset.outside));
      channel.addEventListener('message', (m) => {
        if (m.data !== TAKEN) return;
        channel.close();
        window.close();
      });
      channel.postMessage(word);
    } catch { /* no channel: the page's link goes on */ }
  }
}

customElements.define('b-outwindow', BOutWindow);
customElements.define('b-outdone', BOutDone);
