// <b-speak>: a button that speaks its text with the browser's speech synthesis (CODE-06). The server writes the button as it stays (nothing moves after the first paint); without script the style leaves it out, and where the browser cannot speak it is taken away here.
// A press picks the voice of the exact language, else one of the same language (Indonesian also as "in-", some systems name it so), and with none shows the quiet line next to the button and speaks nothing: never with a wrong voice.
// A press while it speaks stops it. The speed comes from data-rate, which the server has already cut to its range.
const VOICES_WAIT_MS = 1000;
const rateOf = (text) => { const rate = parseFloat(text); return Number.isFinite(rate) ? rate : 1; };
const tag = (lang) => lang.replace('_', '-').toLowerCase();
const primary = (lang) => { const p = tag(lang).split('-')[0]; return p === 'in' ? 'id' : p; };

function voiceFor(voices, lang) {
  const want = tag(lang);
  let close = null;
  for (const voice of voices) {
    const have = tag(voice.lang || '');
    if (have === want) return voice;
    if (!close && primary(have) === primary(want)) close = voice;
  }
  return close;
}

// some browsers give the voices late: with an empty list wait for voiceschanged, for about a second, before saying there is none
function voicesOf(synth) {
  const now = synth.getVoices();
  if (now.length > 0) return Promise.resolve(now);
  return new Promise((resolve) => {
    const done = () => { clearTimeout(timer); synth.removeEventListener('voiceschanged', done); resolve(synth.getVoices()); };
    const timer = setTimeout(done, VOICES_WAIT_MS);
    synth.addEventListener('voiceschanged', done);
  });
}

class BSpeak extends HTMLElement {
  #button = null;
  #hint = null;
  #token = 0;         // names the utterance that counts: the end and the error of an older one are ignored, so the mark stays right
  #speaking = false;
  #onClick = (event) => { event.preventDefault(); event.stopPropagation(); this.#press(); };      // a press on the speaker must not open the row it stands in
  #stop = () => {
    if (!this.#speaking) return;
    this.#token++;
    this.#speaking = false;
    this.#button?.classList.remove('speaking');
    window.speechSynthesis.cancel();
  };

  connectedCallback() {
    const synth = window.speechSynthesis;
    if (!synth || typeof SpeechSynthesisUtterance === 'undefined') { this.hidden = true; return; }
    this.#button = this.querySelector('button[data-speak]');
    this.#hint = this.querySelector('.speak-hint');
    if (!this.#button) return;
    this.#button.addEventListener('click', this.#onClick);
    addEventListener('pagehide', this.#stop);
    synth.getVoices();      // ask once so the first press already finds them
  }

  disconnectedCallback() {
    this.#button?.removeEventListener('click', this.#onClick);
    removeEventListener('pagehide', this.#stop);
    this.#stop();
  }

  async #press() {
    if (this.#speaking) { this.#stop(); return; }
    const synth = window.speechSynthesis;
    const lang = this.#button.getAttribute('data-lang') || '';
    const mine = ++this.#token;
    const voice = voiceFor(await voicesOf(synth), lang);
    if (mine !== this.#token || !this.isConnected) return;      // pressed again or left while it waited for the voices
    if (this.#hint) this.#hint.hidden = voice !== null;
    if (!voice) return;
    synth.cancel();
    const utterance = new SpeechSynthesisUtterance(this.#button.getAttribute('data-speak') || '');
    utterance.lang = voice.lang || lang;
    utterance.voice = voice;
    utterance.rate = rateOf(this.#button.getAttribute('data-rate'));
    const done = () => { if (mine !== this.#token) return; this.#speaking = false; this.#button.classList.remove('speaking'); };
    utterance.addEventListener('end', done);
    utterance.addEventListener('error', done);
    this.#speaking = true;
    this.#button.classList.add('speaking');
    synth.speak(utterance);
  }
}

customElements.define('b-speak', BSpeak);
