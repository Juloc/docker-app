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
const state = await first.storageState();
await first.close();

const report = [];
for (const v of views) {
  const ctx = await browser.newContext({ viewport: v.viewport, colorScheme: v.scheme, storageState: state, locale: 'en-US' });
  const page = await ctx.newPage();
  for (const p of paths) {
    const res = await page.goto(ADDR + p, { waitUntil: 'load' }).catch((e) => ({ status: () => 'ERR ' + e.message.split('\n')[0] }));
    await page.waitForTimeout(250);
    const signedOut = /\/sign-in/.test(page.url()) && !p.startsWith('/sign-in');
    await page.screenshot({ path: `${OUT}/${slug(p)}-${v.name}.png`, fullPage: true });
    let wide = [];
    if (v.viewport.width === 375) {
      wide = await page.evaluate(() => {
        const w = document.documentElement.clientWidth, out = [];
        if (document.documentElement.scrollWidth > w) out.push('document scrollWidth ' + document.documentElement.scrollWidth + ' > ' + w);
        for (const e of document.body.querySelectorAll('*')) {
          const r = e.getBoundingClientRect();
          if (r.width && (r.right > w + 1 || r.left < -1) && !e.closest('[hidden],[aria-hidden=true]') && getComputedStyle(e).position !== 'fixed') out.push(e.tagName.toLowerCase() + (e.className && typeof e.className === 'string' ? '.' + e.className.trim().split(/\s+/)[0] : '') + ' right=' + Math.round(r.right));
        }
        return out.slice(0, 5);
      });
    }
    report.push(`${v.name.padEnd(13)} ${String(res.status()).padEnd(4)} ${p}${signedOut ? '  SIGNED OUT' : ''}${wide.length ? '  STICKS OUT: ' + wide.join('; ') : ''}`);
  }
  await ctx.close();
}
await browser.close();
fs.writeFileSync(`${OUT}/report.txt`, report.join('\n') + '\n');
console.log(report.filter((l) => !/ 200 /.test(l) || /STICKS|SIGNED/.test(l)).join('\n') || 'all pages 200, nothing sticks out');
