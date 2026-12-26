// The keys of the desk's windows (decision 821), as pure functions (no DOM). The keys are a setting: DEFAULT_BINDINGS are the defaults, a person's own keys (localStorage "base.desk.keys", { id: { code, mods } or null }) change single
// entries. Two rules are fixed and not a setting: the desk NEVER takes a key that belongs to the browser or the system (Alt+Tab, Ctrl+Tab, Ctrl+W, F5, Alt+Left ...), and it leaves text fields alone. An own key that is one of those is ignored
// and the default stays. { code (KeyboardEvent.code, the same on every layout), mods: ['alt'|'shift'|'ctrl'|'meta'] }.
export const MODIFIERS = ['ctrl', 'alt', 'shift', 'meta'];

const AS = ['alt', 'shift'];
export const DEFAULT_BINDINGS = Object.freeze([
  // halves, quarters, fill and restore, like Win+arrow
  { id: 'snap.left', code: 'ArrowLeft', mods: AS }, { id: 'snap.right', code: 'ArrowRight', mods: AS },
  { id: 'snap.up', code: 'ArrowUp', mods: AS }, { id: 'snap.down', code: 'ArrowDown', mods: AS },
  // the picker of layouts for the window in front, and its true full screen
  { id: 'layouts', code: 'KeyL', mods: AS }, { id: 'full', code: 'Enter', mods: AS },
].map((b) => Object.freeze({ ...b, mods: Object.freeze([...b.mods]) })));

const sameMods = (a, b) => a.length === b.length && a.every((m) => b.includes(m));

// what an own key may NOT be: a key the browser or the system uses. A key is allowed only with Alt together with Shift or Ctrl (Alt alone opens menus and goes back and forward), never with the Windows or Command key,
// never Tab, Escape or a function key, and not Ctrl+Alt with a key that types a character (that is AltGr on many keyboards).
const PRINTABLE = /^(Key|Digit|Numpad|Minus|Equal|Bracket|Semicolon|Quote|Backquote|Backslash|Comma|Period|Slash|Space|IntlBackslash)/;
const ALWAYS = /^(Tab|Escape|F\d{1,2}|PrintScreen|ContextMenu|CapsLock|NumLock|ScrollLock|Pause|Delete|Insert|Backspace|Home|End|PageUp|PageDown|MetaLeft|MetaRight|AltLeft|AltRight|ControlLeft|ControlRight|ShiftLeft|ShiftRight|Space)$/;
const BROWSER_SHIFT_ALT = new Set(['KeyB', 'KeyT', 'KeyA', 'KeyK', 'KeyF']);      // Alt+Shift+B/T/A/K/F: the toolbars, bookmarks and menus of the common browsers

/** why a key may not be bound, or '' when it may */
export function forbidden(b) {
  if (!b || typeof b.code !== 'string' || !/^[A-Za-z0-9]{1,16}$/.test(b.code) || !Array.isArray(b.mods) || !b.mods.every((m) => MODIFIERS.includes(m))) return 'invalid';
  const mods = new Set(b.mods);
  if (mods.has('meta')) return 'the Windows or Command key belongs to the system';
  if (ALWAYS.test(b.code)) return 'a key of the browser or the system';
  if (!mods.has('alt')) return 'a key without Alt belongs to the browser and the page';
  if (!mods.has('shift') && !mods.has('ctrl')) return 'Alt alone opens menus and goes back and forward';
  if (mods.has('ctrl') && PRINTABLE.test(b.code)) return 'Ctrl+Alt with a character key is AltGr';
  if (mods.has('shift') && !mods.has('ctrl') && BROWSER_SHIFT_ALT.has(b.code)) return 'a key of the browser toolbars';
  if (/^Arrow(Left|Right)$/.test(b.code) && !mods.has('shift') && !mods.has('ctrl')) return 'back and forward';
  return '';
}

const validOverride = (o) => !!o && typeof o.code === 'string' && Array.isArray(o.mods) && forbidden(o) === '';

/**
 * The binding that holds: the defaults with the person's own keys on top. An own key that is not allowed (see forbidden) or malformed is ignored, the default stays; null turns an entry off; two entries with the same key
 * keep only the first (the order of the defaults), so a key never does two things.
 */
export function resolveBindings(overrides = {}) {
  const out = [];
  for (const d of DEFAULT_BINDINGS) {
    const o = overrides ? overrides[d.id] : undefined;
    if (o === null) continue;
    const b = validOverride(o) ? { ...d, code: o.code, mods: [...new Set(o.mods)] } : d;
    if (out.some((x) => x.code === b.code && sameMods(x.mods, b.mods))) continue;
    out.push(b);
  }
  return out;
}

/** which binding matches this key event ({ code, ctrlKey, altKey, shiftKey, metaKey }); the modifiers must be exactly these; AltGr never counts (people type characters with it) */
export function matchBinding(list, ev) {
  if (!ev || !ev.code || ev.altGraph) return null;
  const mods = MODIFIERS.filter((m) => ev[m + 'Key']);
  return list.find((b) => b.code === ev.code && sameMods(b.mods, mods)) || null;
}

/** a place where a person types: a key of the desk never fires there (the field keeps its keys) */
export function isTextTarget(el) {
  if (!el || typeof el !== 'object') return false;
  const tag = (el.tagName || '').toLowerCase();
  if (tag === 'textarea' || tag === 'select') return true;
  if (tag === 'input') return !['button', 'checkbox', 'radio', 'submit', 'reset', 'range', 'color', 'file', 'image'].includes((el.type || 'text').toLowerCase());
  return !!el.isContentEditable;
}
