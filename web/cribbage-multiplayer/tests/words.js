/* The review sentences, the target and the match record, over whole games with
 * the computer in both seats.
 *
 *   node tests/words.js
 */
const fs = require('fs'), path = require('path'), vm = require('vm');
const sandbox = {};
vm.createContext(sandbox);
for (const f of ['js/cards.js', 'js/game.js', 'js/ai.js', 'js/view.js', 'js/words.js', '../shared/js/host.js']) {
  vm.runInContext(fs.readFileSync(path.join(__dirname, '..', f), 'utf8'), sandbox, { filename: f });
}
const { Cards: C, Game: G, Host: H, View: V, Words: W } = sandbox.SH;
const fails = [];
let checks = 0;
const check = (ok, why) => { checks++; if (!ok && fails.length < 10) fails.push(why); };
const state = () => JSON.parse(H.save());
const same = (said, want) => check(said === want, 'said "' + said + '", not "' + want + '"');

/* ---- whole games, and a target changed half way through each ---- */
H.useSeed(7);
H.create(JSON.stringify({ names: ['You', 'Bo'], targetScore: 121, difficulty: 'normal' }), '["bot","bot"]');
H.apply(0, '{"type":"start"}');
let games = 0, target = 121, changed = false, counted = '';
for (let move = 0; move < 6000 && games < 6; move++) {
  const s = state();
  for (const seat of [0, 1]) {
    for (const which of JSON.parse(H.words())) {
      const said = H.say(which, seat);
      check(typeof said === 'string' && !/undefined|null|NaN|You deals/.test(said), which + ': ' + said);
    }
    check(H.say('scores', seat).includes('playing to ' + target + '.'), 'the target moved: ' + H.say('scores', seat));
  }
  const line = s.events.filter(e => e.kind === 'count').pop();
  if (line) {
    counted = line.text;
    same(H.say('lastCount', 1), counted);
    check(/\. [A-Z]/.test(counted.slice(counted.indexOf(' with the '))), 'the scoring starts in lower case: ' + counted);
  }
  check(!/You deals/.test(s.events[s.events.length - 1].text), s.events[s.events.length - 1].text);
  if (!changed && s.players.some(p => p.score > 65)) {
    /* Both may be past the new target already. Nobody has won by it. */
    H.configure(JSON.stringify({ targetScore: target === 121 ? 61 : 121 }));
    changed = true;
  }
  if (H.seatToAct() >= 0) { H.botMove(); continue; }
  const last = s.history[s.history.length - 1];
  check(last.gameNumber === s.gameNumber, 'a hand of game ' + s.gameNumber + ' is filed under ' + last.gameNumber);
  const record = JSON.parse(H.transcript(0));
  check(record.includes('Dealer: ' + s.players[last.dealer].name + ', whose crib it was'), 'the record names the wrong dealer');
  check(last.dealer === 1 - s.dealer, 'the deal did not pass');
  if (s.gameOver) {
    games++;
    const scores = s.players.map(p => p.score), w = s.gameWinner;
    check(scores[w] >= target && scores[1 - w] < target, 'the wrong winner at ' + scores + ', playing to ' + target);
    check(s.gameNumber === games, 'game ' + games + ' calls itself game ' + s.gameNumber);
    if (changed) target = target === 121 ? 61 : 121;
    changed = false;
  }
  H.apply(0, '{"type":"nextHand"}');
}
check(games === 6, 'only ' + games + ' games finished');

/* ---- a table that carries on from another ---- */
H.create(JSON.stringify({ names: ['A', 'B'], match: { gamesWon: [2, 1], gameNumber: 4 } }), '["bot","bot"]');
H.apply(0, '{"type":"start"}');
while (state().phase === 'cutForDeal') H.botMove();
check(state().gameNumber === 4 && state().gamesWon.join() === '2,1', 'the record was not carried on');
check(!('match' in state().config), 'the record stayed in the settings');
check(G.createGame({ names: ['A', 'B'], match: { gamesWon: [9, 0], gameNumber: 9 } }).gamesWon.join() === '0,0',
  'a room can be opened with games already won');

/* ---- why two cards can't be thrown ---- */
const [a, b] = state().players.map(p => p.hand.map(c => c.id));
const thrown = cards => JSON.parse(H.apply(0, JSON.stringify({ type: 'discard', cards })));
same(thrown([a[0], a[0]]).reason, 'choose two different cards');
same(thrown([a[0], b[0]]).reason, 'the ' + C.name(C.get(b[0])) + ' is not in your hand');
for (const junk of ['XX', 'constructor', null, {}]) {
  const r = thrown([a[0], junk]);
  check(r.reason === 'that is not a card' && !r.fatal, 'a made-up card: ' + JSON.stringify(r));
}

/* ---- what a card would make, and the same for a page that leaves it out ---- */
const table = G.createGame({ names: ['You', 'Bo'] });
const card = id => C.get(id);
Object.assign(table, { phase: 'play', turn: 0, dealer: 1, handNumber: 1, count: 25, pile: [{ player: 1, card: card('KD') },
  { player: 0, card: card('5C') }, { player: 1, card: card('TS') }], starter: card('2C') });
table.players[0].hand = [card('6H'), card('9D'), card('2S')];
const view = V.forSeat(table, 0);
same(W.hand(view, 0), 'The count is 25. Your three cards: Two of Spades, worth two, makes twenty-seven. ' +
  'Six of Hearts, worth six, makes thirty-one, and scores thirty-one for two. Nine of Diamonds, too big to play.');
same(W.hand(view, 0, true), 'The count is 25. Your three cards: Two of Spades. Six of Hearts. Nine of Diamonds, too big to play.');
check(/You could score thirty-one for two with the Six of Hearts\.$/.test(W.play(view, 0)), W.play(view, 0));
check(!/could score/.test(W.play(view, 0, true)), W.play(view, 0, true));
same(G.illegalReason(table, 0, '9D'), 'it would take the count to thirty-four, past thirty-one');

/* ---- pairs, lowest first ---- */
const pairs = G.scoreHand(['7H', '7S', 'AH', 'AS'].map(card), card('KC'), false);
same(pairs.parts.filter(p => p.kind === 'pair').map(p => p.text).join(', '), 'a pair of aces for two, a pair of sevens for two');

/* ---- a table saved before the last count was kept still has it in the log ---- */
const older = G.createGame({ names: ['You', 'Bo'] });
delete older.lastCount;
same(W.lastCount(V.forSeat(older, 0)), 'Nothing has been counted yet.');
older.events.push({ id: 900, kind: 'count', text: 'Bo counts two.' }, { id: 901, kind: 'info', text: 'Later.' });
same(W.lastCount(V.forSeat(older, 0)), 'Bo counts two.');

/* ---- the computer's quick scoring agrees with the real one ---- */
let roll = 12345;
const next = n => (roll = (roll * 1103515245 + 12345) % 2147483648) % n;
for (let i = 0; i < 20000; i++) {
  const deck = C.newDeck(), kept = [];
  /* One in four all of a suit, or a flush would hardly come up. */
  const suit = C.SUITS[next(4)];
  const pool = i % 4 ? deck : deck.filter(c => c.s === suit);
  while (kept.length < 4) kept.push(pool.splice(next(pool.length), 1)[0]);
  const left = C.newDeck().filter(c => !kept.includes(c));
  const up = left[next(left.length)];
  const quick = sandbox.SH.AI.averageHandValue(kept, [up]), real = G.scoreHand(kept, up, false).total;
  check(quick === real, C.ids(kept).join(' ') + ' with ' + up.id + ': ' + quick + ', not ' + real);
}

console.log('words: ' + checks + ' assertions');
fails.forEach(f => console.log('  FAIL ' + f));
console.log('words: ' + (fails.length ? 'FAILED' : 'OK'));
process.exit(fails.length ? 1 : 0);
