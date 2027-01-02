/* The review sentences and the match record, over whole games with the computer
 * in every seat.
 *
 *   node tests/words.js
 */
const fs = require('fs'), path = require('path'), vm = require('vm');
const sandbox = {};
vm.createContext(sandbox);
for (const f of ['js/cards.js', 'js/game.js', 'js/ai.js', 'js/view.js', 'js/words.js', '../shared/js/host.js']) {
  vm.runInContext(fs.readFileSync(path.join(__dirname, '..', f), 'utf8'), sandbox, { filename: f });
}
const { Game: G, Host: H } = sandbox.SH;
const fails = [];
let checks = 0;
const check = (ok, why) => { checks++; if (!ok && fails.length < 10) fails.push(why); };
const state = () => JSON.parse(H.save());

H.useSeed(7);
H.create(JSON.stringify({ names: ['You', 'Bo', 'Cy', 'Di'], pointsToWin: 5, allowAlone: true, difficulty: 'normal' }),
  '["bot","bot","bot","bot"]');
H.apply(0, '{"type":"start"}');
let games = 0;
for (let move = 0; move < 3000 && games < 6; move++) {
  const s = state();
  for (let seat = 0; seat < 4; seat++) {
    for (const which of JSON.parse(H.words())) {
      const said = H.say(which, seat);
      check(typeof said === 'string' && !/undefined|null|NaN|You is|You has/.test(said), which + ': ' + said);
    }
    /* A card counts from the moment it is played, and only once. */
    if (s.trump) {
      const said = H.say('cardsPlayed', seat);
      const total = said.replace(/of 7/, '').replace(/no cards/g, '0').replace(/one card/g, '1')
        .replace(/two cards/g, '2').replace(/three cards/g, '3').replace(/four cards/g, '4')
        .replace(/five cards/g, '5').replace(/six cards/g, '6').match(/\d+/g).reduce((a, n) => a + +n, 0);
      check(total === s.played.length, s.played.length + ' cards were played but it says ' + said);
    }
  }
  if (H.seatToAct() >= 0) { H.botMove(); continue; }
  const last = s.history[s.history.length - 1];
  check(last.gameNumber === s.gameNumber, 'a hand of game ' + s.gameNumber + ' is filed under ' + last.gameNumber);
  if (s.gameOver) {
    games++;
    check(s.gameNumber === games, 'game ' + games + ' calls itself game ' + s.gameNumber);
    check(H.say('scores', 0).includes('Game ' + games + ' to 5'), 'the finished game is misnumbered: ' + H.say('scores', 0));
  }
  H.apply(0, '{"type":"nextHand"}');
  if (s.gameOver) check(state().gameNumber === games + 1, 'the next game is not numbered on');
}
check(games === 6, 'only ' + games + ' games finished');

/* A table that carries on from another keeps the record, and the deal moves on. */
H.create(JSON.stringify({ names: ['A', 'B', 'C', 'D'], match: { gamesWon: [2, 1], gameNumber: 4, dealer: 1 } }));
H.apply(0, '{"type":"start"}');
const on = state();
check(on.gameNumber === 4 && on.gamesWon.join() === '2,1' && on.dealer === 2, 'the record was not carried on');
check(!('match' in on.config), 'the record stayed in the settings');
/* A room makes its table from what a player sent, so the same words there do nothing. */
check(G.createGame({ names: ['A', 'B', 'C', 'D'], match: { gamesWon: [9, 0], gameNumber: 9, dealer: 1 } })
  .gamesWon.join() === '0,0', 'a room can be opened with games already won');

/* Why a card can't be played, and why one can't be put back. */
H.useSeed(3);
H.create('{"names":["A","B","C","D"]}', '["bot","bot","bot","bot"]');
H.apply(0, '{"type":"start"}');
while (state().phase === 'bid1') H.apply(H.seatToAct(), state().bidLog.length ? '{"type":"order"}' : '{"type":"pass"}');
const dealer = state().dealer;
const elsewhere = state().players[(dealer + 1) % 4].hand[0].id;
check(JSON.parse(H.apply(dealer, JSON.stringify({ type: 'discard', card: elsewhere }))).reason === 'that card is not in your hand',
  'the wrong reason for putting back a card not held');

console.log('words: ' + checks + ' assertions');
fails.forEach(f => console.log('  FAIL ' + f));
console.log('words: ' + (fails.length ? 'FAILED' : 'OK'));
process.exit(fails.length ? 1 : 0);
