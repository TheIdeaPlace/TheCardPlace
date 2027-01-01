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

const plan = () => {
  const cases = [];
  const add = (game, seats, hands, config = {}) => {
    for (const difficulty of ['easy', 'normal', 'hard']) {
      cases.push({ game, seats, hands, seed: 1000 + cases.length, config: { ...config, difficulty } });
    }
  };
  add('hearts', 4, 5);
  add('spades', 4, 4);
  add('euchre', 4, 6);
  add('euchre', 4, 6, { stickTheDealer: true });
  add('cribbage-multiplayer', 2, 2);
  for (const n of [3, 4, 5, 6]) add('sheephead-multiplayer', n, 4, { numPlayers: n });
  return cases;
};

const cases = record ? plan() : JSON.parse(fs.readFileSync(file, 'utf8'));
let bad = 0;
for (const c of cases) {
  const box = vm.createContext({});
  for (const f of ['js/cards', 'js/game', 'js/ai', 'js/view', '../shared/js/host', '../shared/tests/conformance/play']) {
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
if (record) fs.writeFileSync(file, '[\n' + cases.map(c => '  ' + JSON.stringify(c)).join(',\n') + '\n]\n');
console.log(`${record ? 'Recorded' : 'Checked'} ${cases.length} games.`);
if (!cases.length || bad) process.exit(1);
