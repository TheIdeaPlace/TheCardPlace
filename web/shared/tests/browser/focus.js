/* The keyboard is never left nowhere.
 *
 * A control that is used is often taken off the page: the card that was played,
 * the Pass button, the choice that was cleared. This plays every game with real
 * keys, with "move focus on my turn" on and off, and after everything that can
 * take a control away asks where the keyboard is. It asks the opposite too:
 * somebody who went to the log, or is reading a card, is not moved.
 *
 *   node shared/tests/browser/focus.js euchre
 */
const path = require('path');
const { pathToFileURL } = require('url');
const { puppeteerFor } = require('./harness.js');

const game = process.argv[2];
const root = path.join(__dirname, '..', '..', '..', game);
const puppeteer = puppeteerFor(root);
if (!puppeteer) { console.log('SKIP: puppeteer not installed'); process.exit(0); }

const fails = [];
const seen = {};
let checks = 0;
const check = (c, m) => { checks++; if (!c) fails.push(m); };
const saw = what => { seen[what] = (seen[what] || 0) + 1; };
const sleep = ms => new Promise(r => setTimeout(r, ms));

/* Runs in the page before anything else. */
function prepare(seed) {
  let s = seed;
  Math.random = () => { s = (s * 1103515245 + 12345) & 0x7fffffff; return s / 0x7fffffff; };
  /* The pace the test asks for is 900, and it needn't take that long. */
  const real = window.setTimeout;
  window.setTimeout = (f, ms, ...a) => real(f, ms === 900 && !T.slow ? 90 : ms, ...a);

  const T = window.T = { focused: [], drop: false, slow: false };
  const where = a => !a || a === document.body ? 'nowhere'
    : a.closest('dialog') ? 'dialog' : a.closest('#hand') ? 'hand' : a.closest('#actions') ? 'action'
    : a.closest('#log') ? 'log' : a.id || a.tagName;
  document.addEventListener('focusin', e => {
    const now = T.look();
    T.focused.push(where(e.target) + ':' + (e.target.dataset.id || e.target.textContent.slice(0, 30)));
    T.onTurn = T.onTurn || !!now && now.mine && !now.pending && (e.target.getAttribute('aria-disabled') !== 'true' || 'blocked');
  });
  T.said = [];
  document.addEventListener('DOMContentLoaded', () => document.querySelectorAll('[aria-live], [role="alert"], [role="status"]')
    .forEach(n => new MutationObserver(() => n.textContent.trim() && T.said.push(n.textContent))
      .observe(n, { childList: true, characterData: true, subtree: true })));
  const actions = () => [...document.querySelectorAll('#actions button')];
  const cards = () => [...document.querySelectorAll('#hand .card')];

  T.look = () => {
    const v = SH.Table.view();
    if (!v) return null;
    const me = SH.Table.seat(), a = document.activeElement;
    const over = /^(handOver|roundOver|gameOver)$/.test(v.phase);
    const mine = !over && (v.phase === 'passing' ? !v.passedIn[me]
      : v.phase === 'discard' && v.players[me].hasDiscarded !== undefined ? !v.players[me].hasDiscarded
      : v.phase === 'cutForDeal' || SH.Game.seatToAct(v) === me);
    const old = [...document.querySelectorAll('#hand [tabindex="0"]')];
    return {
      phase: v.phase, over, mine, pace: document.getElementById('opt-pace').value, pending: !!SH.Table.pending(),
      focus: where(a), card: a && a.dataset && a.dataset.id, label: a && a.textContent.slice(0, 40),
      cards: cards().length,
      buttons: actions().map(b => b.textContent),
      moment: JSON.stringify([v.phase, v.turn, v.handNumber, v.dealNumber, v.countStage, v.picker, v.trump, v.dealer, cards().length, (v.trick || v.pile || []).length, v.tricksPlayed, document.querySelectorAll('#log li').length]),
      stray: !!a && !!a.closest('#hand') && (old.length !== 1 || old[0] !== a)
    };
  };
  /* The control for the next part of our move, or null. */
  T.next = passBids => {
    const v = SH.Table.view(), now = T.look();
    const find = re => actions().find(b => re.test(b.textContent));
    if (!now.mine && !now.over) return find(/^Continue/);
    const bid = document.getElementById('bid-select');
    if (bid) {
      if (!bid.value) { bid.value = '3'; bid.dispatchEvent(new Event('change', { bubbles: true })); }
      return find(/^Bid/);
    }
    if (v.phase === 'bid1' || v.phase === 'bid2' || v.phase === 'pick') {
      return passBids && find(/^Pass/) || find(/^(Order|Take|Name|Pick)/) || find(/^Pass/);
    }
    if (/^(passing|discard|bury)$/.test(v.phase)) {
      const commit = find(/^(Pass these|Put back|Throw|Bury)/);
      const need = v.phase === 'passing' ? 3 : v.phase === 'bury' ? parseInt(commit.textContent.split('of ')[1], 10)
        : v.players[SH.Table.seat()].hasDiscarded === undefined ? 1 : 2;
      const chosen = cards().filter(c => c.getAttribute('aria-pressed') === 'true').length;
      return chosen >= need ? commit : cards().find(c => c.getAttribute('aria-pressed') === 'false');
    }
    if (v.phase === 'play') {
      const c = cards().find(c => c.getAttribute('aria-disabled') !== 'true');
      if (c) return c;
    }
    return actions()[0];
  };
  /* A table over a slow wire, which can also lose what is sent. Hearts and
   * Spades always play through LocalServer; the others are moved to it. */
  document.addEventListener('DOMContentLoaded', () => {
    const create = SH.LocalServer.create;
    SH.LocalServer.create = o => {
      const server = create(Object.assign({}, o, T.latency ? { latency: T.latency } : {}));
      const connect = server.connect;
      server.connect = (seat, fn) => {
        const link = connect(seat, fn);
        const send = link.send;
        link.send = m => { if (T.drop) { T.drop = false; return; } send(m); };
        return link;
      };
      T.server = server;
      return server;
    };
  });
}

async function open(browser, autofocus, errors, opts = {}) {
  const page = await browser.newPage();
  page.on('pageerror', e => errors.push(e.message));
  page.on('dialog', d => d.dismiss());
  await page.evaluateOnNewDocument(prepare, opts.seed || 20260825);
  await page.goto(pathToFileURL(path.join(root, 'index.html')).href, { waitUntil: 'load' });
  await page.evaluate((autofocus, pace, latency) => {
    T.latency = latency;
    const change = (id, key, value) => {
      const n = document.getElementById(id);
      n[key] = value;
      n.dispatchEvent(new Event('change', { bubbles: true }));
    };
    change('opt-pace', 'value', pace);
    change('opt-autofocus', 'checked', autofocus);
  }, autofocus, opts.pace || '900', opts.latency || 0);
  await page.focus('#setup-form [type="submit"]');
  await page.keyboard.press('Enter');
  if (opts.latency && await page.evaluate(() => SH.Table.isLocal())) {
    await page.evaluate(() => {
      /* The computer players stop in this tab, and the room takes over. */
      const cfg = SH.Table.localState().config;
      const real = SH.AI.act;
      const server = SH.LocalServer.create({ config: cfg, botDelay: 900 });
      const room = server.peek();
      SH.AI.act = s => s === room && real(s);
      SH.Table.startOnline(null, fn => server.connect(null, fn));
    });
    await sleep(opts.latency * 3);
    await page.evaluate(() => { SH.Table.act({ type: 'start' }); });
  }
  return page;
}

const look = page => page.evaluate(() => T.look());

/* Nowhere is right only when our cards are gone and the others are finishing. */
function placed(now, when) {
  check(!now.stray, when + ': focus was on a card that is not the tab stop');
  if (!now.cards && now.focus === 'nowhere' && now.buttons.every(b => /^Continue/.test(b))) { saw('nothing to be on'); return; }
  check(now.focus === 'hand' || now.focus === 'action', when + ': focus was ' + now.focus);
}

async function until(page, ok, what, each) {
  const began = Date.now();
  let now;
  while (Date.now() - began < 12000) {
    now = await look(page);
    if (now && each) each(now);
    if (now && ok(now)) return now;
    await sleep(15);
  }
  throw new Error('timed out waiting for ' + what + ': ' + JSON.stringify(now));
}
const ours = n => (n.mine || n.over) && !n.pending;

/* Speech waits its turn, and longer on a busy machine. True, or what was said. */
async function hears(page, re) {
  for (let i = 0; i < 150; i++) {
    if (re.test(await page.evaluate(() => T.said.join(' ')))) return true;
    await sleep(20);
  }
  return page.evaluate(() => T.said.join(' '));
}

async function hold(page, key, times = 6) {
  for (let i = 0; i < times; i++) { await page.keyboard.down(key); await sleep(20); }
  await page.keyboard.up(key);
}

const setting = (page, id, value) => page.evaluate((id, value) => {
  const n = document.getElementById(id);
  n.value = value;
  n.dispatchEvent(new Event('change', { bubbles: true }));
}, id, value);

async function press(page, passBids) {
  const was = await look(page);
  const did = await page.evaluate(passBids => {
    const n = T.next(passBids);
    n.focus();
    T.focused = [];
    T.onTurn = false;
    const ids = [...document.querySelectorAll('#hand .card')].map(c => c.dataset.id);
    const at = ids.indexOf(n.dataset.id);
    return { what: n.dataset.id || n.textContent, choosing: n.hasAttribute('aria-pressed'),
      next: at < 0 ? null : ids[at + 1] || ids[at - 1] };
  }, passBids);
  await page.keyboard.press('Enter');
  return Object.assign(did, { was });
}

/* A whole hand and into the next, asking after every step. */
async function hand(browser, autofocus, passBids, seed, pace = '900') {
  const errors = [];
  const page = await open(browser, autofocus, errors, { seed, pace });
  const tag = 'pace ' + pace + ', ' + (autofocus ? 'on' : 'off') + ', ';
  /* At the wait-for-me pace, Continue is ours to press too. */
  const ready = n => ours(n) || (pace === '-1' && !n.pending && n.buttons.some(b => /^Continue/.test(b)));
  let now = await until(page, ready, 'the first turn');
  placed(now, tag + 'the game began');
  let plays = 0;
  for (let i = 0; i < 140 && !now.over; i++) {
    const phase = now.phase, mine = now.mine;
    const asks = pace === '900' && i % 2 === 1;
    await page.evaluate(slow => { T.slow = slow; }, asks);
    const did = await press(page, passBids);
    const when = tag + 'after "' + did.what + '" in ' + phase;
    if (did.choosing) { placed(now = await look(page), when); continue; }
    const first = await until(page, n => n.moment !== did.was.moment, 'the move to land: ' + did.what,
      n => pace === '0' || placed(n, when));
    if (pace === '900' && phase === 'play' && did.next && !first.mine && !first.over) {
      check(first.card === did.next, when + ', focus went to ' + (first.card || first.focus) + ', not the next card, ' + did.next);
      saw('the next card');
      if (asks) {
        /* It can't be played yet, and has to say so. */
        await page.evaluate(() => { T.said = []; });
        await page.keyboard.press('Enter');
        const said = await hears(page, /cannot play|Not your turn/i);
        check(said === true, when + ', Enter on the next card said: ' + said);
        saw('a card that waits');
      }
    }
    now = await until(page, ready, 'our turn', n => pace === '0' && !ready(n) || placed(n, when));
    const moves = await page.evaluate(() => T.focused), turn = await page.evaluate(() => T.onTurn);
    if (autofocus && now.mine && now.phase === 'play' && mine) {
      check(turn, when + ', our turn came and nothing was focused for it');
      if (!/hearts|spades/.test(game)) check(turn !== 'blocked', when + ', our turn came on a card that cannot be played');
      saw('told of the turn');
    }
    /* Once to somewhere to wait, and once when the turn comes. */
    check(moves.length <= (autofocus && pace !== '0' ? 2 : 1), when + ', focus moved ' + moves.length + ' times: ' + moves.join(', '));
    if (moves.length) saw('moved on after ' + phase);
    if (phase === 'play') plays++;
  }
  check(now.over, tag + 'the hand did not finish: ' + now.phase);
  check(now.focus === 'action', tag + 'the hand ended and focus was ' + now.focus);
  check(plays > 3, tag + 'only ' + plays + ' plays');
  await page.keyboard.press('Enter');
  now = await until(page, n => !n.over && ready(n), 'the next hand');
  placed(now, tag + 'the next hand began');
  check(!errors.length, 'the page threw: ' + errors.slice(0, 3).join(' / '));
  await page.close();
}

async function toThePlay(page) {
  const ready = n => ours(n) || (!n.pending && n.buttons.some(b => /^Continue/.test(b)) && n.pace === '-1');
  let now = await until(page, ready, 'our turn');
  for (let i = 0; i < 60 && !(now.phase === 'play' && now.mine); i++) {
    const did = await press(page, false);
    if (!did.choosing) await until(page, n => n.moment !== did.was.moment, 'the move to land: ' + did.what);
    now = await until(page, ready, 'our turn');
  }
  return now;
}

/* With the setting off, somebody who has gone somewhere stays there. */
async function leftAlone(browser) {
  const errors = [];
  const page = await open(browser, false, errors, { seed: 7 });
  let now = await toThePlay(page);
  const places = [
    ['the log', p => p.keyboard.press('g'), 'log'],
    ['the toolbar', p => p.focus('#btn-settings'), 'btn-settings'],
    ['nothing, by clicking', p => p.evaluate(() => document.activeElement.blur()), 'nowhere']
  ];
  let i = 0;
  /* Not after our last card: then there was nowhere to go from. */
  for (; i < 12 && !now.over && now.cards > 1; i++) {
    const did = await press(page, false);
    await until(page, n => n.moment !== did.was.moment, 'the card to go');
    const [name, go, want] = places[i % 3];
    await sleep(20);
    await go(page);
    now = await until(page, ours, 'our turn', n => check(n.focus === want, 'somebody went to ' + name + ' and was moved to ' + n.focus));
    await sleep(40);
    now = await look(page);
    check(now.focus === want, 'somebody went to ' + name + ' and, on their turn, was moved to ' + now.focus);
    saw('left at ' + name);
  }
  check(!errors.length, 'the page threw: ' + errors.slice(0, 3).join(' / '));
  await page.close();
}

/* The control goes while a dialog is over it. */
async function dialog(browser, autofocus) {
  const page = await open(browser, autofocus, []);
  let now = await toThePlay(page);
  for (let i = 0; i < 6 && !now.over && !seen['a control went behind a dialog']; i++) {
    const did = await press(page, false);
    now = await until(page, n => n.moment !== did.was.moment, 'the card to go');
    const go = await page.evaluate(() => {
      const b = [...document.querySelectorAll('#actions button')].find(b => /^Continue/.test(b.textContent));
      if (!b) return false;
      b.focus();
      document.getElementById('btn-settings').click();
      return true;
    });
    if (!go) { now = await until(page, ours, 'our turn'); continue; }
    now = await until(page, n => ours(n) && !n.buttons.some(b => /^Continue/.test(b)), 'our turn',
      n => check(n.focus === 'dialog', 'a dialog was open and focus went to ' + n.focus));
    await page.keyboard.press('Escape');
    await sleep(60);
    now = await look(page);
    placed(now, 'the dialog closed on a control that had gone');
    saw('a control went behind a dialog');
  }
  await page.close();
}

/* A held key is one press, whatever focus does under it. */
async function held(browser, autofocus, pace, key) {
  const page = await open(browser, autofocus, [], { seed: 7, pace });
  await toThePlay(page);
  const was = await look(page);
  await page.evaluate(() => T.next(false).focus());
  await hold(page, key, 20);
  const now = await look(page);
  check(now.cards === was.cards - 1, key + ' was held at pace ' + pace + ' and played ' + (was.cards - now.cards) + ' cards');
  saw('a key held');
  await page.close();
}

/* Plays our card, at the pace where the others wait for Continue. */
async function toContinue(page) {
  const waits = n => !n.mine && !n.pending && n.buttons.some(b => /^Continue/.test(b));
  let now = await toThePlay(page);
  for (let i = 0; i < 8; i++) {
    const did = await press(page, false);
    now = await until(page, n => n.moment !== did.was.moment && (ours(n) || waits(n)), 'our card to land');
    if (waits(now)) return now;
  }
  throw new Error('never came to Continue');
}

/* N held is one press. N with Alt is the browser's. Keys that are meant to
 * repeat still do: the arrows, and anything typed. */
async function repeats(browser) {
  const page = await open(browser, false, [], { seed: 7, pace: '-1' });
  await toContinue(page);
  await page.evaluate(() => {
    const act = SH.AI.act;
    T.acts = 0;
    SH.AI.act = function () { T.acts++; return act.apply(this, arguments); };
  });
  await page.keyboard.down('Alt');
  await hold(page, 'n');
  await page.keyboard.up('Alt');
  await sleep(60);
  let acts = await page.evaluate(() => T.acts);
  check(!acts, 'Alt+N moved the game ' + acts + ' times');
  await hold(page, 'n');
  await sleep(60);
  acts = await page.evaluate(() => T.acts);
  check(acts === 1, 'N was held and moved the game ' + acts + ' times');

  /* The first is the press, and the rest are repeats. */
  const at = box => page.evaluate(box => [...document.getElementById(box).children].indexOf(document.activeElement), box);
  await page.evaluate(() => document.querySelector('#hand .card').focus());
  await hold(page, 'ArrowRight', 3);
  check(await at('hand') > 1, 'an arrow was held in the hand and went to card ' + (await at('hand') + 1));
  await page.keyboard.press('g');
  await hold(page, 'ArrowDown', 3);
  check(await at('log') > 1, 'an arrow was held in the log and went to entry ' + (await at('log') + 1));

  /* One field in a dialog, and one on the page. */
  await page.keyboard.down('Shift');
  await page.keyboard.press('B');
  await page.keyboard.up('Shift');
  check((await look(page)).focus === 'dialog', 'the key for a bug report did not open it');
  await page.focus('#bug-what');
  for (const key of ['n', '3', 'Enter']) await hold(page, key, 3);
  const typed = await page.evaluate(() => document.getElementById('bug-what').value);
  check(typed === 'nnn333\n\n\n', 'n, 3 and Enter were held in the bug report and typed ' + JSON.stringify(typed));
  await page.keyboard.press('Escape');
  await sleep(80);
  await page.evaluate(() => {
    const field = document.createElement('input');
    field.id = 'a-field';
    document.body.appendChild(field);
    field.focus();
  });
  for (const key of ['n', '3']) await hold(page, key, 3);
  const field = await page.evaluate(() => document.getElementById('a-field').value);
  check(field === 'nnn333', 'n and 3 were held in a field and typed ' + JSON.stringify(field));
  saw('keys that repeat');
  await page.close();
}

/* The others stop: one of them fails, or the pace changes under Continue. */
async function stalled(browser, autofocus) {
  let page = await open(browser, autofocus, [], { seed: 7, pace: '0' });
  let now = await toThePlay(page);
  await page.evaluate(() => { SH.AI.act = () => { T.failed = true; throw new Error('a fault for the test'); }; });
  for (let i = 0; i < 4 && !await page.evaluate(() => T.failed); i++) { await press(page, false); await sleep(60); }
  check(await page.evaluate(() => T.failed), 'no computer player failed');
  await sleep(900);
  placed(await look(page), 'a computer player failed');
  saw('a computer player failed');
  await page.close();

  /* In Hearts and Spades the pace is fixed when the game starts. */
  for (const pace of /hearts|spades/.test(game) ? [] : ['0', '900']) {
    page = await open(browser, autofocus, [], { seed: 7, pace: '-1' });
    now = await toContinue(page);
    await page.focus('#btn-settings');
    await setting(page, 'opt-pace', pace);
    await until(page, n => n.moment !== now.moment && ours(n), 'the others to move when the pace became ' + pace);
    saw('the pace changed at Continue');
    await page.close();
  }

  /* To waiting and back while a computer player is about to move. */
  if (/hearts|spades/.test(game)) return;
  page = await open(browser, autofocus, [], { seed: 7 });
  await toThePlay(page);
  await page.evaluate(() => { T.slow = true; });
  for (let i = 0; i < 6; i++) {
    const did = await press(page, false);
    now = await until(page, n => n.moment !== did.was.moment, 'our card to land');
    if (!now.mine && !now.over) break;
    now = await until(page, ours, 'our turn');
  }
  check(!now.mine && !now.over, 'no computer player was about to move');
  await setting(page, 'opt-pace', '-1');
  await sleep(200);
  await setting(page, 'opt-pace', '900');
  const before = now.cards;
  await until(page, ours, 'our turn after the pace went to waiting and back');
  await sleep(1300);
  now = await look(page);
  check(now.cards === before, 'the pace went to waiting and back, and our hand went from ' + before + ' to ' + now.cards);
  saw('the pace changed and changed back');
  await page.close();
}

/* Cards chosen, and the connection gone until the next hand. */
async function missed(browser) {
  const page = await open(browser, false, [], { latency: 40, seed: SEEDS[0] });
  let now = await until(page, ours, 'our turn');
  for (let i = 0; i < 20 && !now.over; i++) {
    const did = await press(page, false);
    if (!did.choosing) {
      await until(page, n => n.moment !== did.was.moment, 'the move to land');
      now = await until(page, ours, 'our turn');
      continue;
    }
    const chosen = () => page.evaluate(() => document.querySelectorAll('#hand [aria-pressed="true"]').length);
    check(await chosen() === 1, 'a card was chosen and ' + await chosen() + ' say so');
    await page.evaluate(() => {
      const s = T.server.peek();
      s['dealNumber' in s ? 'dealNumber' : 'handNumber']++;
      T.server.start();
    });
    await sleep(200);
    check(await chosen() === 0, 'a card chosen in one hand was still chosen in the next');
    saw('a hand missed');
    break;
  }
  await page.close();
}

/* Is this number a card we can play at the first turn of the held-key deal? */
async function playable(browser, key) {
  const page = await open(browser, false, [], { seed: 7, pace: '0' });
  await toThePlay(page);
  const can = await page.evaluate(i => {
    const c = document.querySelectorAll('#hand .card')[i];
    return !!c && c.getAttribute('aria-disabled') !== 'true';
  }, Number(key) - 1);
  await page.close();
  return can;
}

/* Away from the cards: making a table, the help, and the end of the log. */
async function elsewhere(browser) {
  const page = await open(browser, false, [], { seed: 7 });
  await toThePlay(page);
  if (await page.$('#a11y-to-rules')) {
    await page.focus('#btn-a11y');
    await page.keyboard.press('Enter');
    await page.focus('#a11y-to-rules');
    await page.keyboard.press('Enter');
    await sleep(80);
    const at = await look(page);
    check(at.focus === 'rules-h', 'the help sent us to the rules and focus went to ' + at.focus);
    saw('the rules from the help');
  }
  await page.evaluate(() => {
    const log = document.getElementById('log');
    while (log.children.length < 200) {
      const li = document.createElement('li');
      li.tabIndex = -1;
      li.textContent = 'old';
      log.appendChild(li);
    }
  });
  const now = await look(page);
  await page.evaluate(() => { T.next(false).click(); document.querySelector('#log li:last-child').focus(); });
  await until(page, n => n.moment !== now.moment, 'something to be logged');
  await sleep(300);
  const at = await look(page);
  check(at.focus === 'log', 'the oldest entry went while it was read, and focus went to ' + at.focus);
  saw('the end of the log');
  await page.close();

  const lobby = await browser.newPage();
  await lobby.evaluateOnNewDocument(prepare, 7);
  await lobby.goto(pathToFileURL(path.join(root, 'index.html')).href, { waitUntil: 'load' });
  await lobby.evaluate(() => {
    SH.Net.createTable = () => new Promise((_, no) => setTimeout(() => no(new Error('no')), 100));
    (document.getElementById('play-online') || document.getElementById('setup-online')).click();
    document.getElementById('lobby-create').focus();
  });
  await lobby.keyboard.press('Enter');
  await sleep(300);
  const on = await lobby.evaluate(() => document.activeElement.id);
  check(on === 'lobby-create', 'a table could not be made and focus was on ' + (on || 'nothing'));
  saw('a table not made');
  await lobby.close();
}

/* Into a game from the lobby, on our turn, and then somebody else sits down. */
async function entering(browser, seed) {
  const page = await browser.newPage();
  await page.evaluateOnNewDocument(prepare, seed);
  await page.goto(pathToFileURL(path.join(root, 'index.html')).href, { waitUntil: 'load' });
  await page.evaluate(() => {
    /* The browser remembers it from the last page, and only on can move anybody. */
    const auto = document.getElementById('opt-autofocus');
    auto.checked = true;
    auto.dispatchEvent(new Event('change', { bubbles: true }));
    SH.Table.onChange(() => {
      const now = T.look();
      if (T.first === undefined && now && now.phase !== 'idle') T.first = now.mine;
    });
    SH.Net.connect = (o, fn) => SH.LocalServer.create({ config: { names: ['a', 'b', 'c', 'd'], numPlayers: 4 }, botDelay: 30, latency: 10 }).connect(null, fn);
    (document.getElementById('play-online') || document.getElementById('setup-online')).click();
    document.getElementById('lobby-code').value = 'ABCDE';
    document.getElementById('lobby-code').focus();
  });
  await page.keyboard.press('Enter');
  await sleep(120);
  await page.focus('#lobby-start');
  await page.keyboard.press('Enter');
  const now = await until(page, n => n.phase !== 'idle' && ours(n), 'our turn from the lobby');
  await sleep(60);
  placed(await look(page), 'we came in from the lobby');
  await page.focus('#btn-settings');
  for (let i = 0; i < 2; i++) {
    await page.evaluate(() => T.server.start());
    await sleep(60);
    const at = await look(page);
    check(at.focus === 'btn-settings', 'we came in from the lobby, went to Settings in ' + now.phase + ', and were moved to ' + at.focus);
  }
  saw('in from the lobby');
  const first = await page.evaluate(() => T.first);
  if (first) saw('in from the lobby to our turn');
  await page.close();
  return first;
}

/* A slow table that refuses, or never answers, or has something else happen. */
async function online(browser, autofocus, seed) {
  const errors = [];
  const page = await open(browser, autofocus, errors, { latency: 40, seed });
  const tag = 'at a table, ' + (autofocus ? 'on' : 'off') + ', ';
  let now = await until(page, ours, 'our turn');
  placed(now, tag + 'the game began');
  let played = 0, refusedButton = false;
  for (let i = 0; i < 60 && !now.over && played < 3; i++) {
    const phase = now.phase;
    const choosing = await page.evaluate(() => T.next(false).hasAttribute('aria-pressed'));
    if (!choosing && (!played || !refusedButton)) {
      const what = await page.evaluate(() => {
        const real = SH.Game.applyAction;
        SH.Game.applyAction = () => { SH.Game.applyAction = real; return { ok: false, reason: 'a refusal for the test' }; };
        const n = T.next(false);
        n.focus();
        T.focused = [];
        return n.dataset.id || n.textContent;
      });
      await page.keyboard.press('Enter');
      const check1 = n => check(n.card === what || n.label === what.slice(0, 40), tag + '"' + what + '" in ' + phase +
        ' was sent or refused and focus went to ' + n.focus + ' ' + (n.card || n.label));
      await until(page, n => !n.pending, 'the refusal', check1);
      await sleep(60);
      check1(await look(page));
      const moves = await page.evaluate(() => T.focused);
      check(!moves.length, tag + 'a refusal moved focus: ' + moves.join(', '));
      saw(phase === 'play' ? 'a card refused' : 'a button refused');
      refusedButton = true;
    }
    if (phase === 'play') {
      /* Somebody sits down, say: the table is sent again and nothing has moved. */
      for (const to of ['#btn-settings', '#hand .card:last-child']) {
        await page.focus(to);
        await page.evaluate(() => { T.focused = []; T.server.start(); });
        await sleep(120);
        const moves = await page.evaluate(() => T.focused);
        check(!moves.length, tag + 'the table was sent again and focus moved: ' + moves.join(', '));
      }
      saw('the table sent again');
      played++;
    }
    const did = await press(page, false);
    if (did.choosing) { now = await look(page); continue; }
    await until(page, n => n.moment !== did.was.moment, 'the move to land: ' + did.what);
    now = await until(page, ours, 'our turn', n => placed(n, tag + 'after "' + did.what + '"'));
  }
  if (!autofocus && !now.over) {
    await page.evaluate(() => { T.drop = true; });
    const did = await press(page, false);
    await until(page, n => !n.pending, 'the table to be given up on');
    await sleep(60);
    now = await look(page);
    check(now.card === did.what || now.label === did.what.slice(0, 40), tag + 'an unanswered move left focus on ' + now.focus);
    saw('a move never answered');
  }
  check(!errors.length, 'the page threw: ' + errors.slice(0, 3).join(' / '));
  await page.close();
}

/* "Clear selection" goes when it is used. */
async function clearing(browser, seed) {
  const page = await open(browser, false, [], { seed });
  let now = await until(page, ours, 'our turn');
  for (let i = 0; i < 400 && !seen['a selection cleared']; i++) {
    const did = await press(page, false);
    if (!did.choosing) {
      await until(page, n => n.moment !== did.was.moment, 'the move to land');
      now = await until(page, ours, 'our turn');
      if (now.over) break;
      continue;
    }
    const there = await page.evaluate(() => {
      const b = [...document.querySelectorAll('#actions button')].find(b => /^Clear selection/.test(b.textContent));
      if (b) b.focus();
      return !!b;
    });
    if (!there) break;
    await page.keyboard.press('Enter');
    await sleep(40);
    now = await look(page);
    /* Cribbage keeps the button, with nothing to clear. In the others it can't be used. */
    const kept = await page.evaluate(() => [...document.querySelectorAll('#actions button')]
      .some(b => /^Clear/.test(b.textContent) && !b.disabled));
    check(kept ? /^Clear/.test(now.label) : now.focus === 'hand', 'the selection was cleared and focus was ' + now.focus);
    saw('a selection cleared');
  }
  await page.close();
}

/* Deals where we get to pick up the blind, which the others usually do first. */
const SEEDS = /sheephead/.test(game) ? [1, 3] : [20260825, 7];

/* What each game can't help but come to. If it stops, this has stopped looking. */
const MUST = ['moved on after play', 'the next card', 'a card that waits', 'told of the turn', 'a key held',
  'the end of the log', 'a table not made', 'in from the lobby to our turn', 'keys that repeat',
  'a computer player failed', 'left at the log', 'left at the toolbar', 'left at nothing, by clicking',
  'a card refused', 'the table sent again', 'a move never answered']
  .concat(/hearts|spades/.test(game) ? [] : ['a control went behind a dialog', 'the pace changed at Continue', 'the pace changed and changed back'])
  .concat(game === 'hearts' ? ['moved on after passing', 'a selection cleared'] : [])
  .concat(game === 'spades' ? ['moved on after bidding'] : [])
  .concat(game === 'euchre' ? ['moved on after bid1', 'moved on after bid2'] : [])
  .concat(/cribbage/.test(game) ? ['moved on after discard', 'moved on after count'] : [])
  .concat(/sheephead/.test(game) ? ['moved on after pick', 'moved on after bury', 'a selection cleared'] : [])
  .concat(/hearts|cribbage|sheephead/.test(game) ? ['a hand missed'] : [])
  .concat(['a button refused']);

(async () => {
  const browser = await puppeteer.launch({ args: ['--no-sandbox', '--disable-dev-shm-usage'] });
  let dialogs = 0;
  try {
    for (const autofocus of [true, false]) {
      await hand(browser, autofocus, false, SEEDS[0]);
      await hand(browser, autofocus, true, SEEDS[1]);
      await hand(browser, autofocus, false, SEEDS[0], '0');
      await hand(browser, autofocus, false, SEEDS[0], '-1');
      for (const pace of ['0', '900', '-1']) await held(browser, autofocus, pace, 'Enter');
      if (!/hearts|spades/.test(game)) {
        for (const key of '123456') {
          if (await playable(browser, key)) { await held(browser, autofocus, '0', key); break; }
        }
      }
      await dialog(browser, autofocus);
      dialogs += seen['a control went behind a dialog'] || 0;
      seen['a control went behind a dialog'] = 0;
      await online(browser, autofocus, SEEDS[0]);
      await stalled(browser, autofocus);
    }
    await elsewhere(browser);
    /* A deal where the first turn is ours, and one where we wait for it. */
    for (let seed = 7; seed < 27 && !await entering(browser, seed); seed++);
    await repeats(browser);
    if (!/spades/.test(game)) await missed(browser);
    await leftAlone(browser);
    await clearing(browser, SEEDS[0]);
    seen['a control went behind a dialog'] = dialogs === 2;
  } finally {
    await browser.close();
  }
  MUST.forEach(m => check(seen[m], 'this never came to: ' + m));
  console.log(game + ': ' + checks + ' checks of where the keyboard is');
  if (fails.length) {
    console.error('FAIL:');
    [...new Set(fails)].slice(0, 15).forEach(f => console.error('  - ' + f));
    process.exit(1);
  }
  console.log('The keyboard is never left nowhere.');
})().catch(e => {
  [...new Set(fails)].slice(0, 15).forEach(f => console.error('  - ' + f));
  console.error('focus: ' + e.stack);
  process.exit(1);
});
