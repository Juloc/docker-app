// What the file pick decides without the page (SEC-05): which messages of the Files window are believed and which hidden values a field may hold. Pure, so node runs it (FilePickTests).
// A ticket or a slot is 256 random bits of the Files app as base64url (43 characters). Nothing else ever becomes a hidden input of the form.
export const TICKET = /^[A-Za-z0-9_-]{43}$/;
const MAX_FILES = 50;

/** The value of a hidden input `{field}.pick`: `files:{ticket}`; null for anything else. */
export function pickValue(kind, id) {
  if (kind === 'files' && typeof id === 'string' && TICKET.test(id)) return 'files:' + id;
  return null;
}

/** The kind and the id of a value as `pickValue` writes it; null when it is not of that shape. */
export function readPickValue(value) {
  if (typeof value !== 'string') return null;
  const at = value.indexOf(':');
  if (at < 0) return null;
  const kind = value.slice(0, at), id = value.slice(at + 1);
  return pickValue(kind, id) === null ? null : { kind, id };
}

const text = (v, max) => typeof v === 'string' && v.length > 0 && v.length <= max;

/**
 * The message of the Files window, or null when it is not to be believed: it must come from the origin of Files AND from the window this dialog opened (its frame, never another window of that
 * origin, never a window of another origin), and have the shape of the contract (version 1, a known type, tickets of the right shape). The answer is a plain value: `{ type: 'pick', files }`,
 * `{ type: 'save', slot }`, `{ type: 'ready' }` or `{ type: 'cancel' }`.
 */
export function acceptMessage(event, filesOrigin, ...windows) {
  if (!event || typeof filesOrigin !== 'string' || filesOrigin.length === 0 || event.origin !== filesOrigin) return null;
  if (!event.source || !windows.some((w) => w && w === event.source)) return null;
  const d = event.data;
  if (!d || typeof d !== 'object' || d.v !== 1) return null;
  if (d.type === 'base.files.cancel') return { type: 'cancel' };
  if (d.type === 'base.files.ready') return { type: 'ready' };
  if (d.type === 'base.files.save') return typeof d.slot === 'string' && TICKET.test(d.slot) ? { type: 'save', slot: d.slot } : null;
  if (d.type !== 'base.files.pick' || !Array.isArray(d.files) || d.files.length === 0 || d.files.length > MAX_FILES) return null;
  const files = [];
  for (const f of d.files) {
    if (!f || typeof f !== 'object' || typeof f.ticket !== 'string' || !TICKET.test(f.ticket) || !text(f.name, 255)) return null;
    files.push({ ticket: f.ticket, name: f.name, size: Number.isFinite(f.size) && f.size >= 0 ? f.size : 0, type: text(f.type, 100) ? f.type : '' });
  }
  return { type: 'pick', files };
}

/** Whether a file of the device fits the field's accept list (`.pdf`, `image/*`, `image/png`); an empty list takes everything. */
export function fits(file, accept) {
  const list = String(accept || '').split(',').map((a) => a.trim().toLowerCase()).filter(Boolean);
  if (!list.length) return true;
  const name = String(file.name || '').toLowerCase(), type = String(file.type || '').toLowerCase();
  return list.some((a) => (a.startsWith('.') ? name.endsWith(a) : a.endsWith('/*') ? type.startsWith(a.slice(0, -1)) : type === a));
}
