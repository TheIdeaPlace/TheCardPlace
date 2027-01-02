/* The review sentences, what a seat is told about the partner, and the refusals,
 * over whole hands with the computer in every seat.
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
const same = (said, want) => check(said === want, 'said "' + said + '", not "' + want + '"');
const state = () => JSON.parse(H.save());
const holder = s => s.players.findIndex(p => p.hand.some(c => c.id === 'JD'));

/* ---- whole hands ---- */
const seen = { kept: 0, secret: 0, unknown: 0, partnerTag: 0, shown: 0, leaster: 0, doubled: 0 };
for (const n of [3, 4, 5, 6]) {
  const names = ['You', 'Bo', 'Cy', 'Di', 'Ed', 'Fay'].slice(0, n);
  H.useSeed(40 + n);
  H.create(JSON.stringify({ names, numPlayers: n, allPass: n === 5 ? 'leaster' : 'redeal', difficulty: 'normal',
    blackQueenDoubler: true, redQueenDoubler: true, redealDoubler: true }), JSON.stringify(names.map(() => 'bot')));
  for (const which of JSON.parse(H.words())) check(typeof H.say(which, 0) === 'string', which + ' before the deal');
  same(H.say('status', 0), 'Ready to start.');
  same(H.say('picker', 0), 'The hand has not been dealt.');
  H.apply(0, '{"type":"start"}');

  for (let move = 0; move < 2500; move++) {
    const s = state(), has = holder(s), sides = s.phase === 'bury' || s.phase === 'play';
    for (let seat = 0; seat < n; seat++) {
      for (const which of JSON.parse(H.words())) {
        const said = H.say(which, seat);
        check(!/undefined|null|NaN|\.\.|\bYou (is|picks|wins|loses|takes)\b/.test(said), which + ': ' + said);
      }
      const P = H.say('picker', seat), O = H.say('playOrder', seat);
      const mine = O.split('. ').find(line => line.includes(', ' + names[seat])) || '';
      if (n === 3 || !sides || s.isLeaster || s.partnerRevealed) {
        if (s.partnerRevealed && n > 3) seen.shown++;
        if (s.isLeaster) seen.leaster++;
        continue;
      }
      const buried = s.buried.some(c => c.id === 'JD');
      if (seat === s.picker && (has === seat || buried)) {
        seen.kept++;
        check(/You have the Jack of Diamonds yourself/.test(P), s.phase + ', picker holds the jack: ' + P);
      } else if (seat === s.picker) {
        check(/Somebody else holds the Jack/.test(P), s.phase + ', picker has a partner: ' + P);
      } else if (seat === has) {
        seen.secret++;
        check(/You hold the Jack of Diamonds, so you are the secret partner/.test(P), 'the secret partner hears: ' + P);
        if (s.phase === 'play') { seen.partnerTag++; check(/, partner/.test(mine), 'the partner\'s own line: ' + mine); }
      } else {
        seen.unknown++;
        check(/the partner is still unknown/.test(P), 'another seat hears: ' + P);
        check(!/, (partner|alone)/.test(O), 'another seat is told the sides: ' + O);
      }
    }
    const trumps = n === 4 ? 12 : 14;
    check(H.say('cardsPlayed', 0).startsWith('Trump played: ' + s.played.filter(C.isTrump).length + ' of ' + trumps + '. '), H.say('cardsPlayed', 0));
    if (s.phase === 'handOver') {
      check(s.played.filter(C.isTrump).length + s.buried.concat(s.dealt && s.isLeaster ? s.dealt.blind.map(C.get) : []).filter(C.isTrump).length === trumps, n + ' players: trump do not add up to ' + trumps);
      check(s.result.label && s.result.winners.length > 0, 'a result with no label or winners');
      if (!s.isLeaster) check(s.result.winners.every(i => s.result.deltas[i] > 0) &&
        s.result.winners.length === s.result.deltas.filter(d => d > 0).length, 'the wrong winners: ' + JSON.stringify(s.result));
      if (/Doubled by/.test(s.result.summary)) seen.doubled++;
      if (s.handNumber > 25) break;
      H.apply(0, '{"type":"nextHand"}');
    } else if (s.phase === 'pick' && s.handNumber % 5 === 0) H.apply(s.turn, '{"type":"pass"}');
    else H.botMove();
  }
}
for (const k in seen) check(seen[k] > 0, 'never reached: ' + k);

/* ---- a table laid out by hand ---- */
const card = id => C.get(id);
const cards = text => text.split(' ').map(card);
function table() {
  const t = G.createGame({ names: ['You', 'Bo', 'Cy', 'Di', 'Ed'], numPlayers: 5, allPass: 'leaster' });
  G.newHand(t);
  Object.assign(t, { dealer: 4, turn: 0, leader: 0, blind: cards('AS 7C'), events: [], nextEventId: 0 });
  ['QC QS JD AC KC 9H', 'QH QD AD TD AH TH', 'JC JS JH 9S 8S 7S', 'KD 9D 8D TC 9C 8C', '7D TS KS KH 8H 7H']
    .forEach((h, i) => { t.players[i].hand = cards(h); });
  return t;
}
const t = table();
const reason = (seat, action) => {
  const before = JSON.stringify(t), r = G.applyAction(t, seat, action);
  check(!r.ok && !r.fatal && JSON.stringify(t) === before, 'not refused cleanly: ' + JSON.stringify([action, r]));
  check(!/\.$/.test(r.reason || ''), 'a reason with its own period: ' + r.reason);
  return r.reason;
};
same(reason(1, { type: 'pick' }), 'it is not your turn');
same(reason(0, { type: 'bury', cards: ['AC', 'KC'] }), 'there is nothing to bury');
same(reason(0, { type: 'play', card: 'AC' }), 'it is not time to play a card');
G.applyAction(t, 0, { type: 'pick' });
same(t.events.filter(e => e.audience === 0).map(e => e.text).join('|'), 'From the blind: Ace of Spades, Seven of Clubs.');
check(!JSON.stringify(G.eventsFor(t, 1)).includes('Ace of Spades'), 'another seat heard what was in the blind');
same(W.prompt(V.forSeat(t, 0), 0), 'You picked. Choose 2 cards to bury, then choose Bury.');
same(W.idle(V.forSeat(t, 1), 1), 'for review, You are burying');
same(reason(1, { type: 'bury', cards: ['QH', 'QD'] }), 'only the picker buries');
same(reason(0, { type: 'bury', cards: ['AC'] }), 'bury exactly 2 cards');
same(reason(0, { type: 'bury', cards: ['AC', 'AC'] }), 'the Ace of Clubs was named twice');
same(reason(0, { type: 'bury', cards: ['AC', 'QH'] }), 'you do not hold the Queen of Hearts');
for (const junk of ['XX', 'constructor', null, {}]) same(reason(0, { type: 'bury', cards: ['AC', junk] }), 'that is not a card');
G.applyAction(t, 0, { type: 'bury', cards: ['AC', 'AS'] });
check(G.eventsFor(t, 0).some(e => e.text === 'You buried 22 points.'), 'the picker was not told what the bury was worth');
check(!JSON.stringify(G.eventsFor(t, 1)).includes('22 points'), 'another seat heard what the bury was worth');
same(W.scores(V.forSeat(t, 0), 0).split(' Running')[0].slice(-22), ' You buried 22 points.');
G.applyAction(t, 0, { type: 'play', card: 'QC' });
same(W.status(V.forSeat(t, 1), 1), 'Trick 1 of 6 — your turn to play.');
same(W.prompt(V.forSeat(t, 1), 1), 'Your turn to play. Trump led. You are winning with Queen of Clubs. 3 points in the trick so far.');
same(W.trick(V.forSeat(t, 1), 1), 'Trick 1 of 6. You, Queen of Clubs, trump, 3 points. Trump led. You are winning with Queen of Clubs. 3 points in the trick so far.');
same(W.trick(V.forSeat(t, 1), 1, true), 'Trick 1 of 6. You, Queen of Clubs. Trump led. You are winning with Queen of Clubs. 3 points in the trick so far.');
same(reason(1, { type: 'play', card: 'AH' }), 'you must follow trump');
same(reason(1, { type: 'play', card: 'KD' }), 'you do not hold the King of Diamonds');
check(/ Worth 48 points\.$/.test(W.hand(V.forSeat(t, 1), 1)), W.hand(V.forSeat(t, 1), 1));
check(!/Worth/.test(W.hand(V.forSeat(t, 1), 1, true)), 'the plain hand has its points');
same(W.who(V.forSeat(t, 2), 2), 'Five players: You, Bo, Cy (you), Di and Ed, dealer. 6 cards each and 2 cards in the blind. ' +
  'The Jack of Diamonds names the picker\'s partner.');

/* ---- three doublers, and who may see them ---- */
const d = table();
Object.assign(d.config, { blackQueenDoubler: true, redQueenDoubler: true });
d.redealDoubler = true;
G.applyAction(d, 0, { type: 'pick' });
G.applyAction(d, 0, { type: 'bury', cards: ['AC', 'AS'] });
const sees = seat => V.forSeat(d, seat).doublers.map(x => x.kind).join();
same([0, 1, 2].map(sees).join('/'), 'black/red/');
while (d.phase !== 'handOver') sandbox.SH.AI.act(d);
check(d.result.summary.includes(' Doubled by You held both black queens, Bo held both red queens and the redeal, so the hand is worth 8 times.'), d.result.summary);
same(sees(2), 'black,red');

console.log('words: ' + checks + ' assertions ' + JSON.stringify(seen));
fails.forEach(f => console.log('  FAIL ' + f));
console.log('words: ' + (fails.length ? 'FAILED' : 'OK'));
process.exit(fails.length ? 1 : 0);
