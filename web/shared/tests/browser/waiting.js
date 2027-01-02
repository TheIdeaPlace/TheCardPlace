/* "Wait for me to continue", on the page.
 *
 * At that pace nothing a computer player does may happen until the player asks,
 * and asking has to be easy: a Continue button that takes focus when the
 * waiting starts, keeps it from one card to the next, and hands it back to the
 * cards when the turn comes round. N does the same from anywhere, and leaves
 * focus where it is. Plays a whole hand, and on into the next.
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
const seen = {};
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
    action: (document.querySelector('#actions [data-advance]') || {}).textContent,
    card: a && a.dataset ? a.dataset.id : undefined,
    sameButton: !!go && go === window.firstButton,
    focus: a && a.classList.contains('continue') ? 'continue'
      : a && a.closest('#actions') ? 'action'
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
  const bidOrPass = async () => {
    await until(page, n => n.phase === 'bidding' ? n.mine : n.phase === 'passing', 'our bid or pass');
    await page.evaluate(() => {
      const bid = document.getElementById('bid-select');
      if (bid) { bid.value = '3'; bid.dispatchEvent(new Event('change', { bubbles: true })); }
      else for (let i = 0; i < 3; i++) document.querySelectorAll('#hand .card')[i].click();
      document.querySelector('#actions [data-advance]').click();
    });
    await until(page, n => n.phase === 'play', 'the play to begin');
  };
  /* A key held down: the press, then the repeats the keyboard sends. */
  const hold = async key => {
    for (let i = 0; i < 4; i++) await page.keyboard.down(key);
    await page.keyboard.up(key);
  };
  await bidOrPass();

  let asked = 0, turns = 0, byKey = 0, fromCard = 0, onContinue = false, ownLast = false;
  const playing = n => n.phase !== 'play' || n.mine || n.button;
  for (let step = 0; step < 80; step++) {
    const at = await until(page, playing, 'our turn or Continue');
    if (at.phase !== 'play') break;
    if (at.mine) {
      check(!at.button, 'Continue is still there on our own turn');
      if (asked && (autofocus || onContinue)) check(at.focus === 'hand', 'our turn came and focus was on ' + at.focus);
      turns++;
      await page.evaluate(() => document.querySelector('#hand .card:not([aria-disabled="true"])').focus());
      await hold('Enter');
      const then = await until(page, n => (n.cards > at.cards || n.phase !== 'play') && playing(n), 'our card to be played');
      check(then.phase !== 'play' || then.cards === at.cards + 1,
        'one press of Enter on a card played ' + (then.cards - at.cards) + ' cards');
      /* The card that had focus has gone, whatever the setting says. */
      const want = then.phase !== 'play' ? 'action' : then.mine ? 'hand' : 'continue';
      check(then.focus === want, 'we played a card and focus went to ' + then.focus + ', not ' + want);
      ownLast = then.phase !== 'play';
      onContinue = then.focus === 'continue';
      continue;
    }
    check(at.button === 'Continue', 'the button says ' + at.button);
    await sleep(120);
    const still = await page.evaluate(look);
    check(still.cards === at.cards, 'a card was played without being asked for');

    await page.evaluate(() => { window.firstButton = document.querySelector('#actions .continue'); });
    /* By the button itself, by key from wherever focus is, and by key while
     * reading the hand. */
    let card = null;
    if (step % 3 === 0) {
      await page.focus('#actions .continue');
      await hold('Enter');
    } else {
      if (step % 3 === 1) {
        card = await page.evaluate(() => {
          const cards = document.querySelectorAll('#hand .card');
          const c = cards[Math.floor(cards.length / 2)];
          if (c) c.focus();
          return c ? c.dataset.id : null;
        });
      }
      await hold('n');
      byKey++;
    }
    asked++;
    onContinue = step % 3 === 0 || (!card && at.focus === 'continue');
    const after = await until(page, n => n.cards > at.cards || n.phase !== 'play', 'the next card');
    await sleep(60);
    const settled = await page.evaluate(look);
    check(settled.cards === after.cards && (after.phase !== 'play' || after.cards === at.cards + 1),
      'one Continue played ' + (settled.cards - at.cards) + ' cards');
    if (after.button) check(after.sameButton, 'the Continue button was rebuilt, so its focus was lost');
    if (after.phase !== 'play' && onContinue) {
      check(settled.focus === 'action', 'the hand ended from Continue and focus went to ' + settled.focus);
    }
    if (card) {
      fromCard++;
      if (!after.mine || !autofocus) {
        check(settled.card === card, 'N was pressed on ' + card + ' and focus went to ' +
          (settled.card || settled.focus));
      }
    }
  }
  const over = await page.evaluate(look);
  check(over.phase === 'handOver', 'the hand did not finish: ' + over.phase);
  check(asked > 20 && byKey > 10 && fromCard > 5,
    'only ' + asked + ' cards were asked for, ' + byKey + ' by key, ' + fromCard + ' from a card');
  check(turns === 13, turns + ' turns of ours came round, not 13');
  seen.ownLast = seen.ownLast || ownLast;

  /* ---- and the next hand works the same way ---- */
  await page.keyboard.press('n');
  await bidOrPass();
  let at = await until(page, playing, 'the next hand');
  while (at.mine) {
    await page.evaluate(() => {
      const c = document.querySelector('#hand .card:not([aria-disabled="true"])');
      c.focus();
      c.click();
    });
    const was = at.cards;
    at = await until(page, n => n.cards > was && playing(n), 'our card in the next hand');
  }
  check(at.button === 'Continue' && !at.sameButton, 'the next hand does not wait');

  /* ---- a fault is said, and there is a way on ---- */
  await page.focus('#actions .continue');
  await page.evaluate(() => {
    window.realAct = SH.AI.act;
    SH.AI.act = () => { throw new Error('a fault for the test'); };
  });
  await page.keyboard.press('Enter');
  const stopped = await until(page, n => n.button !== 'Continue' && n.action, 'the fault to be reported');
  check(stopped.action === 'Start a new game', 'after a fault the button says ' + stopped.action);
  check(stopped.focus === 'action', 'after a fault focus is on ' + stopped.focus);
  await sleep(400);
  const said = await page.evaluate(() => document.getElementById('say-assertive').textContent);
  check(/hit a fault/.test(said), 'a fault was not said: ' + said);
  await page.evaluate(() => { SH.AI.act = window.realAct; });
  await page.keyboard.press('n');
  await until(page, n => n.cards === 0 && (n.phase === 'bidding' ? n.mine : n.phase === 'passing'),
    'a new game after the fault');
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
  console.log('  we played the last card of the hand: ' + !!seen.ownLast);
  console.log(game + ': ' + checks + ' checks of the wait-for-me pace');
  if (fails.length) {
    console.error('FAIL:');
    [...new Set(fails)].slice(0, 12).forEach(f => console.error('  - ' + f));
    process.exit(1);
  }
  console.log('The computer players wait to be asked.');
})().catch(e => {
  [...new Set(fails)].slice(0, 12).forEach(f => console.error('  - ' + f));
  console.error('waiting: ' + e.stack);
  process.exit(1);
});
