// What the two parts that talk to the doors of this origin share (Passkey.js, Push.js): the base64url members of a browser API as bytes and back, the refusal of a door and the one post, with the header X-Base: 1 (SEC-04).

export const toBytes = (text) => {
  const plain = text.replace(/-/g, '+').replace(/_/g, '/');
  return Uint8Array.from(atob(plain.padEnd(Math.ceil(plain.length / 4) * 4, '=')), (c) => c.charCodeAt(0));
};
export const toText = (buffer) => btoa(String.fromCharCode(...new Uint8Array(buffer))).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');

/** A refusal of a door: the code of its error and the purpose a proof is wanted for. */
export class Refused extends Error {
  constructor(status, body) { super(body?.error || 'failed'); this.status = status; this.body = body; }
}

export async function post(url, body) {
  const response = await fetch(url, { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Base': '1' }, body: JSON.stringify(body ?? {}), credentials: 'same-origin' });
  const text = await response.text();
  let json = null;
  try { json = text ? JSON.parse(text) : null; } catch { /* not JSON: no body to read */ }
  if (!response.ok) throw new Refused(response.status, json);
  return json;
}
