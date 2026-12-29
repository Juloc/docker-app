// Which program stands in front on this phone, for the next load of the desk (decision 1132): the server draws the first paint, so the word goes in a cookie (like the battery, decision 1125) and is written as soon as it changes (a reload asks
// for the page before the old one hears of it). A session cookie: the app's id, the address of its window and the page it shows. Pure, tested in node (desk-front.test.mjs); DeskFront.cs reads it.
export const FRONT = 'b_front';
const MAX = 1500;               // characters of the value: a longer page address is left out, the program then opens at its window's address

/** what document.cookie takes for {app, href, at}; null: the home screen, the cookie goes */
export function frontCookie(front, secure) {
  const tail = `; Path=/; SameSite=Lax${secure ? '; Secure' : ''}`;
  const pack = (parts) => encodeURIComponent(parts.join('\n'));
  let value = front?.app ? pack([front.app, front.href ?? '', front.at ?? '']) : '';
  if (value.length > MAX) value = pack([front.app, front.href ?? '', '']);
  return value && value.length <= MAX ? `${FRONT}=${value}${tail}` : `${FRONT}=; Max-Age=0${tail}`;
}
