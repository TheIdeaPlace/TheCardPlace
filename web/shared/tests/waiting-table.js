/* The table in this tab at the "Wait for me to continue" pace, and the two things
 * that can go wrong around it: a fault, and a hand begun before the rules kept
 * the cards played.
 *
 *   node shared/tests/waiting-table.js
 */
const fs = require('fs');
const path = require('path');
const vm = require('vm');

const root = path.join(__dirname, '..', '..');
const FILES = ['js/config.js', 'js/cards.js', 'js/game.js', 'js/ai.js', 'js/view.js', 'js/words.js',
  'shared/js/localserver.js', 'shared/js/table.js'];

const fails = [];
let checks = 0;
const check = (c, m) => { checks++; if (!c) fails.push(m); };
const wait = ms => new Promise(r => setTimeout(r, ms));

function load(dir) {
  const box = { console, Math, Date, JSON, setTimeout, clearTimeout };
  box.window = box;
  box.globalThis = box;
  vm.createContext(box);
  for (const f of FILES) {
    const p = path.join(root, f.startsWith('shared/') ? f : dir + '/' + f);
    vm.runInContext(fs.readFileSync(p, 'utf8'), box, { filename: f });
  }
  return box.SH;
}

const config = { names: ['Ann', 'Bo', 'Cy', 'Di'], numPlayers: 4, difficulty: 'hard' };
const cards = st => st.tricksPlayed * 4 + st.trick.length;

async function until(ok, what) {
  const began = Date.now();
  while (!ok()) {
    if (Date.now() - began > 5000) throw new Error('timed out waiting for ' + what);
    await wait(2);
  }
}

/* Sits at seat 0 and plays up to the first card the table is holding. */
async function toFirstWait(SH) {
  const srv = SH.LocalServer.create({ config, latency: 0, botDelay: -1 });
  SH.Table.startOnline(null, h => srv.connect(null, h));
  await until(() => SH.Table.view(), 'a seat');
  SH.Table.act({ type: 'start' });
  const st = srv.peek();
  for (let i = 0; i < 20; i++) {
    /* Bids and passes go straight through; only our own are made here. */
    await until(() => !SH.Table.pending() && (SH.Game.seatToAct(st) === 0 || st.phase === 'play'), 'our move');
    if (SH.Game.seatToAct(st) !== 0) return srv;
    const before = JSON.stringify([st.phase, cards(st), st.players[0].hand.length, st.turn]);
    const copy = JSON.parse(JSON.stringify(st));
    SH.AI.act(copy);
    if (st.phase === 'bidding') SH.Table.act({ type: 'bid', bid: copy.players[0].bid });
    else if (st.phase === 'passing') {
      SH.Table.act({ type: 'pass', cards: st.players[0].hand.slice(0, 3).map(c => c.id) });
    } else SH.Table.act({ type: 'play', card: SH.Game.legalPlays(st, 0)[0].id });
    await until(() => JSON.stringify([st.phase, cards(st), st.players[0].hand.length, st.turn]) !== before,
      'our move to be made');
  }
  throw new Error('the table never waited');
}

async function run(game) {
  let SH = load(game);

  /* ---- nothing is played until it is asked for, and one thing when it is ---- */
  let srv = await toFirstWait(SH);
  let st = srv.peek();
  const at = cards(st);
  await wait(60);
  check(cards(st) === at, game + ': a computer card was played without being asked for');
  srv.next();
  srv.next();
  await until(() => cards(st) > at, 'the card asked for');
  await wait(60);
  check(cards(st) === at + 1, game + ': asking twice at once played ' + (cards(st) - at) + ' cards');

  /* On our own turn there is nothing to ask for. */
  while (SH.Game.seatToAct(st) !== 0) {
    const n = cards(st);
    srv.next();
    await until(() => cards(st) > n, 'the next card');
  }
  const ours = cards(st);
  srv.next();
  await wait(40);
  check(cards(st) === ours, game + ': asking on our own turn played a card for us');
  srv.stop();

  /* ---- a fault reaches the page ---- */
  SH = load(game);
  srv = await toFirstWait(SH);
  const told = [];
  SH.Table.onFault(m => told.push(m.reason));
  SH.AI.act = () => { throw new Error('a fault for the test'); };
  srv.next();
  await wait(60);
  check(told.length === 1, game + ': a fault was reported ' + told.length + ' times');
  srv.stop();

  /* ---- a hand begun before the rules kept the cards played ---- */
  SH = load(game);
  st = SH.Game.createGame(config);
  check(SH.Game.applyAction(st, 0, { type: 'start' }).ok, game + ': would not start');
  const step = () => {
    if (st.phase === 'handOver') return SH.Game.applyAction(st, 0, { type: 'nextHand' });
    return SH.AI.act(st);
  };
  while (st.phase !== 'play' || cards(st) < 6) step();
  const had = 'played' in st;
  delete st.played;
  const hand = st.dealNumber;
  let guard = 0;
  while (st.phase !== 'handOver' && st.phase !== 'gameOver' && guard++ < 200) {
    for (let s = 0; s < 4; s++) {
      const words = SH.Words.cardsPlayed(SH.View.forSeat(st, s), s);
      check(typeof words === 'string' && words && !/undefined|null|NaN/.test(words),
        game + ': without the cards played, C says ' + words);
      if (had) check(!/Highest still out/.test(words), game + ': C guessed at the cards played: ' + words);
    }
    step();
  }
  check(st.phase === 'handOver', game + ': the hand did not finish, and stopped at ' + st.phase);
  step();
  check(st.dealNumber !== hand, game + ': the next hand was not dealt');
  if (had) {
    check(Array.isArray(st.played) && !st.played.length,
      game + ': the next hand does not keep the cards played');
  }
}

(async () => {
  for (const game of ['hearts', 'spades']) await run(game);
  console.log(checks + ' checks of a waiting table');
  if (fails.length) {
    console.error('FAIL:');
    [...new Set(fails)].slice(0, 12).forEach(f => console.error('  - ' + f));
    process.exit(1);
  }
  console.log('A waiting table plays one card when asked, and says when it has stopped.');
  process.exit(0);
})().catch(e => { console.error('waiting-table: ' + e.stack); process.exit(1); });
