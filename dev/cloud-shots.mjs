// Signs in through the real forms and takes two pictures of every page (see cloud-shots.sh). Paths: arguments, else the menu's places and scripts/walkthrough-pages.txt.
import { createRequire } from 'node:module';
import fs from 'node:fs';
const { chromium } = createRequire(import.meta.url)('playwright');
const { ADDR, OUT, WALK_USER, WALK_PASS, WALK_RECOVERY } = process.env;
let paths = process.argv.slice(2);
if (!paths.length) {
  const own = fs.readFileSync(new URL('../scripts/walkthrough-pages.txt', import.meta.url), 'utf8').split('\n')
    .map((l) => l.trim()).filter((l) => l.startsWith('/') && !l.includes('{{'));
  paths = [...new Set(['/', '/stacks', '/containers', '/images', '/volumes', '/updates', '/history', '/settings', ...own])];
}
const slug = (p) => (p === '/' ? 'start' : p.replace(/^\//, '').replace(/[^a-zA-Z0-9]+/g, '-').replace(/-+$/, '').slice(0, 80));
const views = [
  { name: 'pc-hell', viewport: { width: 1440, height: 900 }, scheme: 'light' },
  { name: 'handy-dunkel', viewport: { width: 375, height: 812 }, scheme: 'dark' },
  ...(process.env.SHOTS_ALL ? [{ name: 'pc-dunkel', viewport: { width: 1440, height: 900 }, scheme: 'dark' }, { name: 'handy-hell', viewport: { width: 375, height: 812 }, scheme: 'light' }] : []),   // SHOTS_ALL=1: the other scheme of both sizes too
  ...(process.env.SHOTS_WIDE ? [{ name: 'pc1920-hell', viewport: { width: 1920, height: 1080 }, scheme: 'light' }] : []),   // SHOTS_WIDE=1: a wide screen too
];

const browser = await chromium.launch();
// sign in once (name and password, then a recovery code: the two-step sign-in), keep the session for the other contexts
const first = await browser.newContext();
const pg = await first.newPage();
await pg.goto(ADDR + '/sign-in');
await pg.fill('input[name=user]', WALK_USER);
await pg.fill('input[name=password]', WALK_PASS);
await Promise.all([pg.waitForNavigation(), pg.click('main form button[type=submit]')]);
await pg.goto(ADDR + '/sign-in/code?recovery=1');
await pg.fill('input[name=code]', WALK_RECOVERY);
await Promise.all([pg.waitForNavigation(), pg.click('main form button[type=submit]')]);
if (/\/sign-in/.test(pg.url())) { console.error((await pg.innerText("main")).slice(0,300)); console.error('cloud-shots: sign-in failed at ' + pg.url()); process.exit(2); }
// SHOTS_ADOPT=shop: take that stack over first (its pages need a version in the database)
if (process.env.SHOTS_ADOPT) { await pg.goto(ADDR + '/adopt/' + process.env.SHOTS_ADOPT); const take = pg.locator('button[form=adopt-one]').first(); if (await take.count()) await Promise.all([pg.waitForNavigation().catch(() => {}), take.click()]); await pg.waitForTimeout(3000);
  // SHOTS_ENV=1: make the .env of that stack and put two made-up variables in it (a throwaway secret, a plain port), so the tab Umgebung has rows
  if (process.env.SHOTS_ENV) {
    pg.setDefaultTimeout(120000);
    const press = async (sel) => { const b = pg.locator(sel).first(); if (await b.count()) await Promise.all([pg.waitForNavigation({ timeout: 120000 }).catch(() => {}), b.click({ noWaitAfter: true })]); };
    await pg.goto(ADDR + '/stacks/' + process.env.SHOTS_ADOPT + '/env/create'); await press('main form button[type=submit], dialog form button[type=submit], form button[type=submit]'); await pg.waitForTimeout(2500);
    for (const [name, value] of [['APP_PORT', '8080'], ['DB_PASSWORD', 'demo-throwaway-1']]) {
      await pg.goto(ADDR + '/stacks/' + process.env.SHOTS_ADOPT + '/env/new');
      await pg.fill('input[name=name]', name); await pg.fill('input[name=value]', value);
      await press('button[form=env-new]'); await pg.waitForTimeout(2500);
    }
  }
}
// the load of the machine is read only once a page has asked for it, and a rate needs two looks: with SHOTS_WARM=<seconds> every page is visited once first
if (Number(process.env.SHOTS_WARM)) { for (const p of paths) await pg.goto(ADDR + p).catch(() => {}); await pg.waitForTimeout(Number(process.env.SHOTS_WARM) * 1000); }
const state = await first.storageState();
await first.close();

const report = [];
for (const v of views) {
  const ctx = await browser.newContext({ viewport: v.viewport, colorScheme: v.scheme, storageState: state, locale: process.env.SHOTS_LOCALE || 'en-US' });
  const page = await ctx.newPage();
  for (const p of paths) {
    const res = await page.goto(ADDR + p, { waitUntil: 'load' }).catch((e) => ({ status: () => 'ERR ' + e.message.split('\n')[0] }));
    await page.waitForTimeout(250);
    const signedOut = /\/sign-in/.test(page.url()) && !p.startsWith('/sign-in');
    await page.evaluate(() => { window.scrollTo(0, 0); document.querySelectorAll('*').forEach((e) => { if (e.scrollTop) e.scrollTop = 0; }); }); await page.waitForTimeout(150);
    await page.screenshot({ path: `${OUT}/${slug(p)}-${v.name}.png`, fullPage: v.viewport.width > 600 });  // the phone at the top of the viewport: a scrolled full-page shot draws the sticky head over the title
    if (process.env.SHOTS_SCROLL && v.viewport.width > 600 && await page.evaluate(() => { const w = document.querySelector('.table-wrap'); if (!w || w.scrollWidth <= w.clientWidth) return false; w.scrollLeft = w.scrollWidth; return true; })) await page.screenshot({ path: `${OUT}/${slug(p)}-${v.name}-scrolled.png` });   // SHOTS_SCROLL=1: a table that scrolls sideways is shown scrolled to its end too
    let wide = [];
    if (v.viewport.width === 375) {
      wide = await page.evaluate(() => {
        const w = document.documentElement.clientWidth, out = [];
        if (document.documentElement.scrollWidth > w) out.push('document scrollWidth ' + document.documentElement.scrollWidth + ' > ' + w);
        for (const e of document.body.querySelectorAll('*')) {
          const r = e.getBoundingClientRect();
          if (r.width && (r.right > w + 1 || r.left < -1) && !e.closest('[hidden],[aria-hidden=true]') && getComputedStyle(e).position !== 'fixed') out.push(e.tagName.toLowerCase() + (e.className && typeof e.className === 'string' ? '.' + e.className.trim().split(/\s+/)[0] : '') + ' right=' + Math.round(r.right));
        }
        // the pill: no place may overlap another place or the page's actions
        const box = [...document.querySelectorAll('.pill .tab:not([style*="none"]), .pill .pill-act > *')].filter((e) => e.offsetWidth).map((e) => [e, e.getBoundingClientRect()]);
        for (let i = 0; i < box.length; i++) for (let j = i + 1; j < box.length; j++) { const a = box[i][1], b = box[j][1]; if (a.left < b.right - 1 && b.left < a.right - 1 && a.top < b.bottom - 1 && b.top < a.bottom - 1) out.push('pill overlap ' + (box[i][0].textContent.trim().slice(0, 12) || box[i][0].className) + ' / ' + (box[j][0].textContent.trim().slice(0, 12) || box[j][0].className)); }
        for (const [e, r] of box) if (r.right > w + 1) out.push('pill part past the edge ' + e.className);
        return out.slice(0, 5);
      });
    }
    // the action pill sticks to the very bottom (UI-RULES D2): the gap between its lower edge and the viewport's, for the pill of a phone (places and actions) and for the pill of actions
    const gap = await page.evaluate(() => [...document.querySelectorAll('.pill, .pill-act, .action-bar')].filter((e) => e.offsetWidth && getComputedStyle(e).position === 'fixed').map((e) => e.className.split(' ')[0] + ' gap=' + Math.round(innerHeight - e.getBoundingClientRect().bottom)).join(', '));
    report.push(`${v.name.padEnd(13)} ${String(res.status()).padEnd(4)} ${p}${signedOut ? '  SIGNED OUT' : ''}${gap ? '  [' + gap + ']' : ''}${wide.length ? '  STICKS OUT: ' + wide.join('; ') : ''}`);
  }
  await ctx.close();
}
await browser.close();
fs.writeFileSync(`${OUT}/report.txt`, report.join('\n') + '\n');
console.log(report.filter((l) => !/ 200 /.test(l) || /STICKS|SIGNED/.test(l)).join('\n') || 'all pages 200, nothing sticks out');
