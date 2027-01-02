/* "Wait for me to continue", on the page.
 *
 * At that pace nothing a computer player does may happen until the player asks,
 * and asking has to be easy: a Continue button that takes focus when the
 * waiting starts, keeps it from one card to the next, and hands it back to the
 * cards when the turn comes round. N does the same from anywhere.
 *
 *   node shared/tests/browser/waiting.js spades
 */
const path = require('path');
const { pathToFileURL } = require('url');
const { puppeteerFor } = require('./harness.js');

const game = process.argv[2];
const root = path.join(__dirname, '..', '..', '..', game);
const puppeteer = puppeteerFor(root);
if (!puppeteer) { console.log('SKIP: puppeteer not installed'); process.exit(0); }

const fails = [];
let checks = 0;
const check = (c, m) => { checks++; if (!c) fails.push(m); };
const sleep = ms => new Promise(r => setTimeout(r, ms));

/* Where the game is, and where focus is. */
const look = () => {
  const v = SH.UI._test.view(), a = document.activeElement;
  const go = document.querySelector('#actions .continue');
  return v && {
    phase: v.phase,
    mine: v.turn === SH.UI._test.seat(),
    cards: v.tricksPlayed * 4 + v.trick.length,
    button: go && go.textContent,
    sameButton: !!go && go === window.firstButton,
    focus: a && a.classList.contains('continue') ? 'continue'
      : a && a.closest('#hand') ? 'hand' : a && (a.id || a.tagName)
  };
};

async function until(page, ok, what) {
  const began = Date.now();
  let now;
  while (Date.now() - began < 15000) {
    now = await page.evaluate(look);
    if (now && ok(now)) return now;
    await sleep(30);
  }
  throw new Error('timed out waiting for ' + what + ': ' + JSON.stringify(now));
}

async function play(browser, autofocus) {
  const page = await browser.newPage();
  const errors = [];
  page.on('pageerror', e => errors.push(e.message));
  /* Seeded, so the same seat leads each time. */
  await page.evaluateOnNewDocument(() => {
    let s = 20260825;
    Math.random = () => { s = (s * 1103515245 + 12345) & 0x7fffffff; return s / 0x7fffffff; };
  });
  await page.goto(pathToFileURL(path.join(root, 'index.html')).href, { waitUntil: 'load' });
  await page.evaluate(autofocus => {
    const change = (id, key, value) => {
      const n = document.getElementById(id);
      n[key] = value;
      n.dispatchEvent(new Event('change', { bubbles: true }));
    };
    change('opt-pace', 'value', '-1');
    change('opt-autofocus', 'checked', autofocus);
    document.getElementById('setup-form')
      .dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
  }, autofocus);

  /* The bid or the pass doesn't wait for anybody but us. */
  await until(page, n => n.phase === 'bidding' ? n.mine : n.phase === 'passing', 'our bid or pass');
  await page.evaluate(() => {
    const bid = document.getElementById('bid-select');
    if (bid) { bid.value = '3'; bid.dispatchEvent(new Event('change', { bubbles: true })); }
    else for (let i = 0; i < 3; i++) document.querySelectorAll('#hand .card')[i].click();
    document.querySelector('#actions [data-advance]').click();
  });

  let asked = 0, turns = 0, byKey = 0, onContinue = false;
  for (let step = 0; step < 24; step++) {
    const at = await until(page, n => n.phase === 'play' && (n.mine || n.button), 'our turn or Continue');
    if (at.mine) {
      check(!at.button, 'Continue is still there on our own turn');
      if (asked && (autofocus || onContinue)) check(at.focus === 'hand', 'our turn came and focus was on ' + at.focus);
      turns++;
      await page.evaluate(() => {
        const card = document.querySelector('#hand .card:not([aria-disabled="true"])');
        card.focus();
        card.click();
      });
      await until(page, n => n.cards > at.cards, 'our card to be played');
      continue;
    }
    check(at.button === 'Continue', 'the button says ' + at.button);
    if (autofocus) check(at.focus === 'continue', 'the table is waiting and focus is on ' + at.focus);
    await sleep(250);
    const still = await page.evaluate(look);
    check(still.cards === at.cards, 'a card was played without being asked for');

    await page.evaluate(() => { window.firstButton = document.querySelector('#actions .continue'); });
    /* By key from wherever focus is, and by the button itself. */
    if (step % 2) { await page.keyboard.press('n'); byKey++; }
    else { await page.focus('#actions .continue'); await page.keyboard.press('Enter'); }
    asked++;
    onContinue = step % 2 ? at.focus === 'continue' : true;
    const after = await until(page, n => n.cards > at.cards || n.phase !== 'play', 'the next card');
    check(after.phase !== 'play' || after.cards === at.cards + 1, 'one Continue played ' + (after.cards - at.cards) + ' cards');
    if (after.button) check(after.sameButton, 'the Continue button was rebuilt, so its focus was lost');
  }
  check(asked > 6 && byKey > 2, 'only ' + asked + ' cards were asked for, ' + byKey + ' by key');
  check(turns > 2, 'only ' + turns + ' turns of ours came round');
  check(!errors.length, 'the page threw: ' + errors.slice(0, 3).join(' / '));
  await page.close();
}

(async () => {
  const browser = await puppeteer.launch({ args: ['--no-sandbox', '--disable-dev-shm-usage'] });
  try {
    await play(browser, true);
    await play(browser, false);
  } finally {
    await browser.close();
  }
  console.log(game + ': ' + checks + ' checks of the wait-for-me pace');
  if (fails.length) {
    console.error('FAIL:');
    [...new Set(fails)].slice(0, 12).forEach(f => console.error('  - ' + f));
    process.exit(1);
  }
  console.log('The computer players wait to be asked.');
})().catch(e => { console.error('waiting: ' + e.stack); process.exit(1); });
