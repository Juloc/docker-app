// What the stylesheets of a page cost the browser: how long the whole page takes to be styled again, how long the developer tools take to show one element and how many
// rules they get for it, and how many elements and rules there are. With --without the stylesheets arrive without the rules of exactly that selector, so a rule can be weighed before it is
// changed. (Deleting a rule in the open page would not do: the browser then handles the whole sheet another way and every number changes, whichever rule it was.)
//
//   node tools/style-cost.cjs <address> [--state <file of a signed-in Playwright context>] [--select <css>] [--without <selector, written as in the file>]
//
// The number of the developer tools jumps for reasons of the browser's own (taking out a rule that has nothing to do with it made it small too): weigh a rule by the other two.
//
// Needs Playwright. Read only: it opens the page and measures; nothing is pressed.
const { chromium } = require('playwright');

const args = process.argv.slice(2);
const option = (name, or) => { const at = args.indexOf(name); return at < 0 ? or : args.splice(at, 2)[1]; };
const state = option('--state'), select = option('--select', 'main a'), without = option('--without');
const address = args[0];
if (!address) { console.error('usage: node tools/style-cost.cjs <address> [--state file] [--select css] [--without selector]'); process.exit(2); }

// a stylesheet without the rules of one selector (its text as it is written there)
function cut(css, selector, taken) {
  for (let at = css.indexOf(selector); at >= 0; at = css.indexOf(selector, at)) {
    const open = at + selector.length + (/^\s*/.exec(css.slice(at + selector.length))[0].length);
    if (css[open] !== '{' || !/(^|[{};/])\s*$/.test(css.slice(Math.max(0, at - 200), at))) { at += selector.length; continue; }
    let depth = 0, end = open;
    do { if (css[end] === '{') depth++; else if (css[end] === '}') depth--; end++; } while (depth && end < css.length);
    css = css.slice(0, at) + css.slice(end);
    taken();
  }
  return css;
}

const middle = (list) => list.sort((a, b) => a - b)[list.length >> 1];

(async () => {
  const browser = await chromium.launch();
  try {
    const context = await browser.newContext({ viewport: { width: 1440, height: 1000 }, ...(state ? { storageState: state } : {}) });
    const page = await context.newPage();
    let taken = 0;
    await page.route('**/*', async (route) => {
      if (route.request().resourceType() !== 'stylesheet') return route.continue();
      const response = await route.fetch();
      await route.fulfill({ response, body: without ? cut(await response.text(), without, () => taken++) : await response.text() });
    });
    await page.goto(address);
    await page.waitForTimeout(600);
    const found = await page.evaluate(() => {
      const count = (owner) => [...owner.cssRules].reduce((sum, rule) => sum + 1 + (rule.styleSheet ? count(rule.styleSheet) : rule.cssRules ? count(rule) : 0), 0);
      return { rules: [...document.styleSheets].reduce((sum, sheet) => sum + count(sheet), 0), elements: document.querySelectorAll('*').length };
    });
    const tools = await context.newCDPSession(page);
    await tools.send('Performance.enable');
    const styled = async () => (await tools.send('Performance.getMetrics')).metrics.find((m) => m.name === 'RecalcStyleDuration').value * 1000;
    const whole = [];
    for (let i = 0; i < 7; i++) {
      const before = await styled();
      await page.evaluate((i) => { document.documentElement.style.setProperty('--style-cost', 'v' + i); document.body.offsetHeight; }, i);      // handed down to every element
      whole.push(await styled() - before);
    }
    const start = await styled();
    for (let i = 0; i < 30; i++) await page.mouse.move(400 + i * 25, 350 + (i % 15) * 35);
    const moved = (await styled() - start) / 30;
    await tools.send('DOM.enable');
    const { root } = await tools.send('DOM.getDocument', {});
    await tools.send('CSS.enable');
    const { nodeId } = await tools.send('DOM.querySelector', { nodeId: root.nodeId, selector: select });
    if (!nodeId) throw new Error('nothing matches ' + select);
    const inspected = [];
    let size = 0;
    for (let i = 0; i < 3; i++) {
      const start = performance.now();
      size = JSON.stringify(await tools.send('CSS.getMatchedStylesForNode', { nodeId })).length;
      inspected.push(performance.now() - start);
    }
    console.log(`${found.elements} elements, ${found.rules} rules${without ? `, ${taken} taken out` : ''}`);
    console.log(`whole page styled again: ${Math.round(middle(whole))} ms`);
    console.log(`a move of the pointer: ${moved.toFixed(1)} ms`);
    console.log(`one element in the developer tools (${select}): ${Math.round(middle(inspected))} ms, ${Math.round(size / 1024)} KB of rules`);
  } finally { await browser.close(); }
})().catch((error) => { console.error(String(error.message ?? error)); process.exit(1); });
