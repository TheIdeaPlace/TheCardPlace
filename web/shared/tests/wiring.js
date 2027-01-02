/* The transport is shared. The wiring to it is not, and that is the risk.
 *
 * table.js, net.js and localserver.js were copied into three games and drifted
 * only in a header comment and one Worker hostname. They are one copy now, and
 * the per-game difference is js/config.js: a name and a URL. That is a much
 * smaller thing to get wrong and a much quieter one — two games sharing a
 * workerBase would not throw, would not fail a unit test, and would put two
 * tables of people into each other's rooms. Nobody would find it from the
 * symptom.
 *
 * So the wiring is checked from outside every game, in one place, because the
 * interesting invariant is the one no single game can see: that the URLs are
 * all different.
 *
 *   node shared/tests/wiring.js
 */
const fs = require('fs');
const path = require('path');
const vm = require('vm');

const root = path.join(__dirname, '..', '..');
/* The workflows live at the top of the REPOSITORY, and the games live in web/.
 * Both of these are derived from `root` rather than written down, so the check
 * moves with the games and keeps failing for the right reason. */
const repoRoot = path.join(root, '..');
const gamesDir = path.basename(root);
const GAMES = ['euchre', 'cribbage-multiplayer', 'sheephead-multiplayer', 'hearts', 'spades'];
const SHARED = ['table.js', 'net.js', 'localserver.js', 'focus.js'];

/* room.js is shared too, but no browser page loads it — it is the Durable
 * Object, imported by each game's Worker. Checked separately below. */
const SHARED_SERVER = ['room.js'];

const fails = [];
let checks = 0;
const check = (cond, msg) => { checks++; if (!cond) fails.push(msg); };

/* ---------------- 1. every game is configured, and distinctly -------------- */

const bases = new Map();
const configs = new Map();

for (const g of GAMES) {
  const p = path.join(root, g, 'js', 'config.js');
  if (!fs.existsSync(p)) { fails.push(g + ': js/config.js is missing'); checks++; continue; }
  const sandbox = { window: {} };
  sandbox.window.window = sandbox.window;
  vm.createContext(sandbox);
  vm.runInContext(fs.readFileSync(p, 'utf8'), sandbox, { filename: g + '/js/config.js' });
  const cfg = sandbox.window.SH && sandbox.window.SH.CONFIG;
  check(!!cfg, g + ': config.js did not set SH.CONFIG');
  if (!cfg) continue;
  configs.set(g, cfg);

  check(typeof cfg.game === 'string' && cfg.game.length > 0,
    g + ': SH.CONFIG.game is empty — it names the game in the log and the page title');
  check(typeof cfg.workerBase === 'string' && /^https:\/\/[^/]+$/.test(cfg.workerBase),
    g + ': SH.CONFIG.workerBase is not a bare https origin (got ' + cfg.workerBase + ')');

  if (bases.has(cfg.workerBase)) {
    fails.push('THE WHOLE POINT OF THIS FILE: ' + g + ' and ' + bases.get(cfg.workerBase) +
      ' both point at ' + cfg.workerBase + '. Two games sharing one room service puts ' +
      'strangers in each other\'s tables and nothing else would have noticed.');
    checks++;
  }
  bases.set(cfg.workerBase, g);
}

/* Each game's Worker should also be recognisably its own, so that a
 * copy-paste that changes the game name and forgets the URL is visible on the
 * page rather than only in a diff. */
for (const [g, cfg] of configs) {
  const stem = g.replace('-multiplayer', '');
  check(cfg.workerBase.includes(stem),
    g + ': workerBase ' + cfg.workerBase + ' does not mention "' + stem +
    '" — copied from another game and not finished?');
}

/* ---------------- 2. the page loads config before it loads the wire -------- */

for (const g of GAMES) {
  const html = fs.readFileSync(path.join(root, g, 'index.html'), 'utf8');

  check(!/src="js\/(table|net|localserver)\.js"/.test(html),
    g + ': index.html still loads its own copy of a shared transport file');

  const iCfg = html.indexOf('js/config.js');
  check(iCfg >= 0, g + ': index.html never loads js/config.js');

  for (const f of SHARED) {
    const tag = '../shared/js/' + f;
    const i = html.indexOf(tag);
    check(i >= 0, g + ': index.html does not load ' + tag);
    if (i >= 0 && iCfg >= 0) {
      check(iCfg < i, g + ': js/config.js is loaded after ' + tag +
        ', so net.js would ask where the Worker is before anybody had said');
    }
  }
}

/* ---------------- 3. the shared files are shared, not copied back ---------- */

for (const g of GAMES) {
  for (const f of SHARED) {
    check(!fs.existsSync(path.join(root, g, 'js', f)),
      g + '/js/' + f + ' is back. It is meant to live in shared/js/ — a copy ' +
      'here loads instead of nothing and drifts silently, which is the state ' +
      'this directory was created to end.');
  }
}

/* ---------------- 4. an unconfigured net.js says so ------------------------ */

{
  const sandbox = { window: {}, console };
  sandbox.window.window = sandbox.window;
  vm.createContext(sandbox);
  vm.runInContext(fs.readFileSync(path.join(root, 'shared', 'js', 'net.js'), 'utf8'),
    sandbox, { filename: 'shared/js/net.js' });
  const Net = sandbox.window.SH && sandbox.window.SH.Net;
  check(!!Net, 'shared/js/net.js did not export SH.Net when loaded without a config');

  /* Loading must not throw — the game has not asked for anything yet. Using it
   * without a config must, and must say which script tag is missing rather
   * than sending every request to a relative URL on the Pages host, which
   * answers 404 in HTML and reads as "the server is down". */
  let msg = '';
  try {
    Net.defaultBase();
    msg = '(no error)';
  } catch (e) { msg = e.message; }
  check(/config\.js/.test(msg),
    'an unconfigured net.js should name js/config.js in its error, said: ' + msg);
}
/* Is this exact line present in a workflow file? A plain line match rather than
 * a regexp: what is being searched for is itself full of slashes and asterisks,
 * and an escaping mistake here would quietly match nothing and report success —
 * which is precisely the failure this section exists to catch, one level up. */
const listed = (text, line) => text.split(String.fromCharCode(10)).some(l => l.trim() === line);


/* ---------------- 5. the Worker imports the shared room, and CI notices ----

   room.js is the Durable Object. It moved into shared/js/ because euchre's and
   cribbage's copies were identical line for line, and sheephead's differed only
   by MISSING the event-log cap — its log grew without bound in an object that is
   meant to live for days.

   Two things have to hold, and neither is visible from inside a game:

     - every Worker imports the shared one, not a copy of its own;
     - every deploy workflow watches shared/js/, or a fix to the server passes
       its tests, merges, and never reaches the Worker. The deploy simply does
       not run. The live room keeps answering, with the old code, silently.

   The second is the one worth having a test for. Nothing else in this repository
   would ever have said a word about it. */

for (const g of GAMES) {
  for (const f of SHARED_SERVER) {
    check(!fs.existsSync(path.join(root, g, 'js', f)),
      g + '/js/' + f + ' is back — the Durable Object belongs in shared/js/');
  }

  const worker = path.join(root, g, 'worker', 'src', 'index.js');
  if (!fs.existsSync(worker)) { fails.push(g + ': no worker/src/index.js'); checks++; continue; }
  const src = fs.readFileSync(worker, 'utf8');
  check(/from ['"][^'"]*shared\/js\/room\.js['"]|import ['"][^'"]*shared\/js\/room\.js['"]/.test(src),
    g + ': its Worker does not import shared/js/room.js');
  check(!/import ['"]\.\.\/\.\.\/js\/room\.js['"]/.test(src),
    g + ": its Worker still imports the game's own js/room.js");
}

{
  const dir = path.join(repoRoot, '.github', 'workflows');
  const deploys = fs.readdirSync(dir).filter(f => /^deploy-.*-room\.yml$/.test(f));

  /* EVERY GAME IN THIS LIST HAS A DEPLOY, not "the counts match".
   *
   * The count equality was a proxy, and it broke the first time a game had a
   * Worker without being a client of the shared transport: hearts ships a room
   * service but its interface still talks to the engine directly, so it is not
   * in GAMES yet and its deploy workflow made four against three. A proxy that
   * fails on a legitimate state is worse than no check — it teaches people to
   * edit the test. The invariant that actually matters is below, and it is
   * applied to every deploy workflow found, hearts included. */
  for (const g of GAMES) {
    const stem = g.replace("-multiplayer", "");
    check(deploys.some(f => f === "deploy" + "-" + stem + "-room.yml"),
      g + " has no deploy-" + stem + "-room.yml");
  }
  check(deploys.length >= GAMES.length,
    "found " + deploys.length + " deploy workflows for " + GAMES.length + " games");
  const sharedJsGlob = "- '" + gamesDir + "/shared/js/**'";
  for (const f of deploys) {
    const y = fs.readFileSync(path.join(dir, f), 'utf8').replace(/\r/g, '');
    /* TheIdeaPlace/TheWorkBench deploys the live rooms until the switch-over.
     * Two repositories deploying one Worker would overwrite each other, so
     * until then a deploy here is LOCKED: no push trigger, and a repository
     * variable that has to be on. The condition stays after the switch-over, so
     * that turning the variable off still stops every deploy. */
    const onPush = /^  push:/m.test(y);
    check(y.includes("if: vars.ROOM_DEPLOYS == 'on' && github.ref == 'refs/heads/main'"),
      f + ' has lost its ROOM_DEPLOYS condition, so nothing stops it deploying.');
    if (onPush) {
      check(listed(y, sharedJsGlob),
        f + ' does not list ' + JSON.stringify(sharedJsGlob.slice(3, -1)) + ' in its ' +
        'paths. room.js lives there, so a fix to the Durable Object would merge ' +
        'green and never deploy.');
    } else {
      check(listed(y, '#     ' + sharedJsGlob),
        f + ' is locked, and the trigger it says to restore has lost ' + sharedJsGlob);
    }
  }
}

/* ---------------- a bug report says where it came from --------------------
 *
 * Every game has a "Report an Issue" button, and what it writes is the only
 * thing a maintainer gets. Two facts decide whether the report can be acted on
 * at all — which build it came from, and which browser — and neither can be
 * recovered afterwards without asking, which costs a round trip and usually the
 * report.
 *
 * Hearts and Spades had neither. They were written after the other three and
 * their reports said "Game: Hearts" and stopped, so a hearts bug arrived naming
 * the game and nothing else. Nothing could see that from inside either game:
 * both were internally consistent, both passed their own suites, and the
 * comparison that matters is with the games next to them.
 *
 * The URL is checked against the directory rather than merely for existing,
 * because the failure that actually happens is a constant copied from the game
 * next door — which produces a report that confidently names the wrong game.
 */
{
  const url = /GAME_URL\s*=\s*'([^']+)'/;
  /* Where the games are published. It changes at the switch-over, with the
   * GAME_URL in each game (docs/MIGRATION.md). */
  const LIVE = 'https://theideaplace.github.io/TheWorkBench/thecardplace/';

  for (const g of GAMES) {
    const src = fs.readFileSync(path.join(root, g, 'js', 'ui.js'), 'utf8');
    const m = url.exec(src);

    check(!!m, g + ': its bug report carries no GAME_URL, so a report from it ' +
      'does not say which build it came from and nobody can tell without asking.');

    if (m) {
      check(m[1] === LIVE + g + '/',
        g + ': GAME_URL is ' + m[1] + ', not ' + LIVE + g +
        '/. Copied from another game? A report that names the wrong one is ' +
        'worse than a report that names none.');
    }

    check(/navigator\.userAgent/.test(src),
      g + ": its bug report does not include the browser. Almost everything " +
      'that goes wrong here goes wrong in one browser and not the others, and ' +
      'the people most likely to file are running a screen reader, where the ' +
      'pairing matters more rather than less.');
  }
}

/* The old game addresses are all on TheWorkBench's site, so the 404.html that
 * forwards them, and the checks on it, stay in that repository.
 *
 * The check that the publishing workflow lists every game also stays there
 * until this repository publishes the site. It has to come back here then
 * (docs/MIGRATION.md, step 1). */

/* ---------------- the landing page counts its own games -------------------
 *
 * "Four card games, free to play in a browser" is the first line anybody reads,
 * and it said four while five were listed below it. Nothing was wrong with the
 * page — every game was there and every link worked — it just opened by
 * miscounting itself, which is the sort of thing a visitor notices and a
 * maintainer never does.
 *
 * It went stale the ordinary way: spades was added, its card was written, and
 * the sentence at the top was not part of adding a game. So the fix is not to
 * write five. It is to make the number something that cannot disagree with the
 * list under it without this failing.
 *
 * Spelled out rather than numeric because that is how the page reads it aloud,
 * and the words are the check — a page that says "5 card games" fails here and
 * should, because it no longer matches the sentence anybody wrote. */
{
  const WORDS = ['no', 'one', 'two', 'three', 'four', 'five',
    'six', 'seven', 'eight', 'nine', 'ten'];
  const page = fs.readFileSync(path.join(root, 'index.html'), 'utf8');

  /* One per game card. The same marker the stylesheet uses, so a card that
   * renders as a game is a card that counts as one. */
  const cards = (page.match(/<li class="game">/g) || []).length;
  check(cards > 0, 'the landing page has no game cards at all — has the markup changed?');

  const lede = /<p class="lede">\s*([A-Za-z]+) card games/.exec(page);
  check(!!lede,
    'the landing page no longer opens with "<something> card games", so the ' +
    'number it claims cannot be checked against the games it lists');

  if (lede && cards > 0) {
    const claimed = WORDS.indexOf(lede[1].toLowerCase());
    check(claimed === cards,
      'the landing page says "' + lede[1] + ' card games" and lists ' + cards +
      '. Whichever is right, they disagree, and the sentence at the top is the ' +
      'one every visitor reads first. It should say "' +
      (WORDS[cards] || cards) + '".');
  }
}
/* ---------------- every link on every page goes somewhere ------------------
 *
 * The move under thecardplace/ broke the "Back to The Card Place" link on all
 * seven game pages and on Cribbage's rules page, and nothing said so for eight
 * commits. The link read `../thecardplace.html`, which was right when a game
 * sat at the top of the repository and became thecardplace/thecardplace.html
 * the moment it did not. Every other relative path in those pages survived the
 * move because it pointed at something that moved too; this one pointed OUT of
 * the directory, which is exactly the kind of path a directory move breaks and
 * exactly the kind nothing else here was looking at.
 *
 * It is not a subtle failure — it is a 404 on the one link that gets a player
 * back to the other games — and every suite in this repository went green over
 * it. The game tests check the page they are given; the shape audit compares
 * the games with each other; neither one follows a link.
 *
 * So: resolve every relative href and src on every page under this directory,
 * and check that the file is there and that a #fragment names an id that
 * exists. That last part is not padding — the landing page reaches each game's
 * rules with `euchre/#rules-h`, and a renamed heading id would silently land
 * somebody at the top of the game instead of at the rules.
 */
{
  const pages = [];
  (function walk(dir) {
    for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
      /* Neither is checked in, and both are full of third-party HTML that
       * would drown the real result. */
      if (e.name === 'node_modules' || e.name.indexOf('preview-t') === 0) continue;
      const p = path.join(dir, e.name);
      if (e.isDirectory()) walk(p);
      else if (e.name.slice(-5) === '.html') pages.push(p);
    }
  })(root);

  check(pages.length > 0, 'no HTML pages found under ' + gamesDir + '/ at all');

  const ids = new Map();
  const idsOf = (file) => {
    if (!ids.has(file)) {
      const html = fs.readFileSync(file, 'utf8');
      ids.set(file, new Set([...html.matchAll(/\sid="([^"]+)"/g)].map(m => m[1])));
    }
    return ids.get(file);
  };

  for (const page of pages) {
    const rel = path.relative(root, page).split(path.sep).join('/');
    const html = fs.readFileSync(page, 'utf8');
    const refs = new Set([...html.matchAll(/(?:src|href)="([^"]+)"/g)].map(m => m[1]));

    for (const ref of refs) {
      /* Somewhere else entirely, or an anchor on this same page — the first is
       * not ours to check and the second is checked below against itself. */
      if (/^(?:[a-z][a-z0-9+.-]*:|\/\/)/i.test(ref)) continue;

      const hash = ref.indexOf('#');
      const filePart = hash === -1 ? ref : ref.slice(0, hash);
      const frag = hash === -1 ? '' : ref.slice(hash + 1);

      let target = page;
      if (filePart) {
        target = path.resolve(path.dirname(page), filePart);
        /* A directory URL is served as its index.html, which is how every
         * "Play Euchre" button on the landing page is written. */
        if (filePart.slice(-1) === '/') target = path.join(target, 'index.html');
        if (!fs.existsSync(target)) {
          fails.push(rel + ' links to ' + JSON.stringify(ref) + ', which does not exist. ' +
            'On the live site that is a 404.');
          checks++;
          continue;
        }
        checks++;
      }

      if (frag && target.slice(-5) === '.html') {
        check(idsOf(target).has(frag),
          rel + ' links to ' + JSON.stringify(ref) + ', but nothing in ' +
          path.relative(root, target).split(path.sep).join('/') +
          ' has that id — the link opens the page at the top instead.');
      }
    }
  }
}

/* ---------------- report -------------------------------------------------- */

console.log('shared wiring: ' + checks + ' checks across ' + GAMES.length + ' games');
for (const [g, cfg] of configs) {
  console.log('  ' + g.padEnd(24) + cfg.game.padEnd(10) + cfg.workerBase);
}

if (fails.length) {
  console.error('\nFAIL (' + fails.length + '):');
  for (const f of fails) console.error('  - ' + f);
  process.exit(1);
}
console.log('Every game is wired to the shared transport, and to its own room service.');
