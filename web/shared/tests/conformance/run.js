/* The recorded games, in Node.
 *
 *   node shared/tests/conformance/run.js            check
 *   node shared/tests/conformance/run.js --record   write games.json again
 *
 * Record again only when a rule, a computer player or a sentence was changed on
 * purpose. The Windows and iOS tests read the same file.
 */
const fs = require('fs'), path = require('path'), vm = require('vm');
const web = path.join(__dirname, '..', '..', '..');
const file = path.join(__dirname, 'games.json');
const record = process.argv.includes('--record');

/* `hands` is a ceiling. Every game that has an end is played to it at least
 * once, and `over` in the recording says so. Sheephead has no end. Hearts and
 * Spades computer players don't read difficulty, so those are just more seeds. */
const plan = () => {
  const cases = [];
  const add = (game, seats, hands, config = {}) => {
    for (const difficulty of ['easy', 'normal', 'hard']) {
      cases.push({ game, seats, hands, seed: 1000 + cases.length, config: { ...config, difficulty } });
    }
  };
  add('hearts', 4, 30, { pointsToWin: 50 });
  add('spades', 4, 30, { pointsToWin: 250 });
  add('euchre', 4, 40);
  add('euchre', 4, 40, { stickTheDealer: true, allowAlone: true });
  add('cribbage-multiplayer', 2, 30, { targetScore: 61 });
  const doublers = { blackQueenDoubler: true, redQueenDoubler: true, redealDoubler: true };
  for (const n of [3, 4, 5, 6]) {
    add('sheephead-multiplayer', n, 6, { numPlayers: n, allPass: 'leaster' });
    add('sheephead-multiplayer', n, 6, { numPlayers: n, allPass: 'redeal', ...doublers });
  }
  return cases;
};

const cases = record ? plan() : JSON.parse(fs.readFileSync(file, 'utf8'));
let bad = 0;
for (const c of cases) {
  const box = vm.createContext({});
  const words = fs.existsSync(path.join(web, c.game, 'js/words.js')) ? ['js/words'] : [];
  for (const f of ['js/cards', 'js/game', 'js/ai', 'js/view', ...words, '../shared/js/host', '../shared/tests/conformance/play']) {
    vm.runInContext(fs.readFileSync(path.join(web, c.game, f + '.js'), 'utf8'), box, { filename: f });
  }
  const { expect, ...input } = c;
  box.input = JSON.stringify(input);
  const began = Date.now();
  const got = JSON.parse(vm.runInContext('playConformanceGame(input)', box));
  if (process.argv.includes('--times')) console.log(c.game, c.seats, c.config.difficulty, Date.now() - began, 'ms');
  if (record) c.expect = got;
  else if (JSON.stringify(got) !== JSON.stringify(expect)) {
    bad++;
    console.log(`FAIL ${c.game} seed ${c.seed}: expected ${JSON.stringify(expect)}, got ${JSON.stringify(got)}`);
  }
}
/* A recording that never reached these proves less than it looks. */
for (const game of new Set(cases.map(c => c.game))) {
  const mine = cases.filter(c => c.game === game).map(c => c.expect);
  if (game !== 'sheephead-multiplayer' && !mine.some(e => e.over)) { bad++; console.log(`FAIL no ${game} game is played to the end`); }
  if (!mine.some(e => e.refusals)) { bad++; console.log(`FAIL no ${game} move is refused`); }
}
if (record) fs.writeFileSync(file, '[\n' + cases.map(c => '  ' + JSON.stringify(c)).join(',\n') + '\n]\n');
console.log(`${record ? 'Recorded' : 'Checked'} ${cases.length} games.`);
if (!cases.length || bad) process.exit(1);
