// <b-hubwindow> and <b-hubdone>: the sign-in through the hub in a window of its own for an INSTALLED app (decision 749, CODE-06).
// An installed app that leaves its address for the hub is kept in a browser frame by Android, even after the way back. So, only in an installed app and never in a frame:
// a press opens the hub's flow in a window of its own, whose way back ends on /sign-in/window; that page tells this window (a channel of this origin) and closes.
// This window then goes on to the next stop, signed in. Without script, in a browser tab and in a frame of a desk the form posts in place, as before.
// A part that says data-framed (decision 1145, the page where an account is connected) does it in a frame of a desk too.
const CHANNEL = 'base-hub-window';
const DONE = '/sign-in/window';
const installed = () => window.top === window
  && (['standalone', 'minimal-ui', 'fullscreen'].some((m) => matchMedia(`(display-mode: ${m})`).matches) || navigator.standalone === true);
const local = (p) => (typeof p === 'string' && p.startsWith('/') && !p.startsWith('//') && !p.startsWith('/\\') ? p : '/');

class BHubWindow extends HTMLElement {
  connectedCallback() {
    if (!installed() && !this.dataset.framed) return;
    const form = this.querySelector('form');
    if (!form) return;
    form.addEventListener('submit', (e) => {
      e.preventDefault();
      let field = form.querySelector('input[name="next"]');
      const next = local(field ? field.value : '/');
      if (!field) { field = document.createElement('input'); field.type = 'hidden'; field.name = 'next'; form.append(field); }
      field.value = DONE + '?next=' + encodeURIComponent(next);
      const name = 'base-hub-signin';
      // opened by script, so the page at its end may close it
      window.open('about:blank', name);
      form.target = name;
      form.submit();
      field.value = next;
      form.removeAttribute('target');
      let gone = false;
      const go = () => { if (!gone) { gone = true; location.assign(next); } };
      try { const ch = new BroadcastChannel(CHANNEL); ch.addEventListener('message', () => { ch.close(); go(); }); } catch { /* no channel: the person comes back by closing the window */ }
      // back in this window (the other one closed or was put away): look again, with the session if the sign-in is done
      const back = () => { if (document.visibilityState === 'visible') { document.removeEventListener('visibilitychange', back); go(); } };
      document.addEventListener('visibilitychange', back);
    });
  }
}

// <b-hubframe>: the sign-in through the hub for an app in a frame of ANOTHER site's desk (decision 759). A press opens the flow in a window of its own (a window needs the press); that window ends on /sign-in/window?frame=1
// and posts a one-time code to THIS frame, to its own origin only; the frame then posts the code to /sign-in/frame, which makes the frame's own session. Without script, or when the window is blocked, the form posts in place.
const FRAME_TYPE = 'base-hub-frame';
class BHubFrame extends HTMLElement {
  connectedCallback() {
    const begin = this.querySelector('form'), trade = this.querySelectorAll('form')[1];
    if (!begin || !trade) return;
    begin.addEventListener('submit', (e) => {
      let field = begin.querySelector('input[name="next"]');
      const next = local(field ? field.value : '/');
      const win = window.open('about:blank', 'base-hub-frame-signin');
      if (!win) return;                        // blocked: the form posts in place
      e.preventDefault();
      if (!field) { field = document.createElement('input'); field.type = 'hidden'; field.name = 'next'; begin.append(field); }
      field.value = DONE + '?frame=1&next=' + encodeURIComponent(next);
      begin.target = 'base-hub-frame-signin';
      begin.submit();
      field.value = next;
      begin.removeAttribute('target');
      const listen = (m) => {
        // only our own origin, only the window we opened, only the one message
        if (m.origin !== location.origin || m.source !== win || !m.data || m.data.type !== FRAME_TYPE || typeof m.data.code !== 'string') return;
        window.removeEventListener('message', listen);
        trade.querySelector('input[name="code"]').value = m.data.code;
        trade.querySelector('input[name="next"]').value = local(m.data.next || next);
        trade.submit();
      };
      window.addEventListener('message', listen);
    });
  }
}

class BHubDone extends HTMLElement {
  connectedCallback() {
    if (this.dataset.frame === '1') {
      // the window of a frame (decision 759): the code goes to the window that opened this one, to its own origin and to nobody else; no opener, no other way
      const opener = window.opener;
      if (this.dataset.code && opener && !opener.closed) {
        opener.postMessage({ type: FRAME_TYPE, code: this.dataset.code, next: local(this.dataset.next) }, location.origin);
        setTimeout(() => window.close(), 300);
      } else {
        const lost = this.querySelector('p');
        if (lost) lost.hidden = false;
      }
      return;
    }
    try { const ch = new BroadcastChannel(CHANNEL); ch.postMessage(local(this.dataset.next)); ch.close(); } catch { /* the app's window looks again when the person comes back to it */ }
    // the browser closes only a window a script opened (the app's); any other stays, and the page's link goes on
    setTimeout(() => window.close(), 300);
  }
}

customElements.define('b-hubwindow', BHubWindow);
customElements.define('b-hubdone', BHubDone);
customElements.define('b-hubframe', BHubFrame);
