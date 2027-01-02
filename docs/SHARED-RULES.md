# One set of rules

**Decision:** the browser games' JavaScript (`cards.js`, `game.js`, `ai.js` and `view.js` in each
game's `web/<game>/js/`) is the one copy of the rules, the computer players and what each seat may
see. Windows and iOS run those files instead of their own C# and Swift versions. Screens, focus,
speech, pace, storage and networking stay native.

**Status:** all five games on Windows and iOS use them. The old engines stay until their replacements
have passed on each platform.

## Why JavaScript

- It is already the referee. The five online rooms run these exact files, so a game between
  platforms uses them whatever the apps do offline.
- It needs nothing from a browser: no page, timers, clock or storage, only `Math.random`.
- iOS includes a JavaScript engine (JavaScriptCore), so the app gains no dependency. The scripts
  ship inside the app; nothing is downloaded.
- Windows uses Jint, a JavaScript engine written in .NET. It has no native files, so the single
  signed program for x64 and Arm64 keeps working.

## What else was considered

| Choice | Why not |
| --- | --- |
| A Rust or C++ core with WebAssembly for the web | A fourth rewrite of five games, native builds for every processor, and new server code for rooms that work today |
| Compiling the C# or Swift engines to WebAssembly | Large downloads for a web page, and the live rooms would have to be replaced |
| Keeping three versions with shared tests | It is what we have, and every rule change is still made three times |
| V8 on Windows (ClearScript) | Faster, but adds native files for each processor. It is the fallback if Jint is ever too slow |

## How it fits together

`web/shared/js/host.js` is the door: one table, JSON in and out. `src/TheCardPlace.Rules` opens it
on Windows and `ios/CardGamesKit/Sources/SharedRules` on iOS, with the same methods. An app gives
it real random numbers; a seed is for tests and demos.

Each table has its own JavaScript engine, because every game uses the same global names.

The host offers what a screen needs: each seat's view, what it has heard, what it may play and why
a card is refused, computer moves, who is in each chair, settings, saving and loading. Its
comments say what to do when something goes wrong.

## The proof

`web/shared/tests/conformance/games.json` holds 39 seeded games. Node, Jint and JavaScriptCore each
play them and must produce the same fingerprint. After every move it takes in who moved, what every
seat heard, what every seat can see and what the next seat may play. It also tries thousands of
moves that must be refused, and takes in the reasons.

- Hearts, Spades, Euchre and Cribbage are played to the end of the game.
- Sheephead has no end. It is played with 3 to 6 players, with leasters, redeals and doublers.
- Euchre, Cribbage and Sheephead are played at every difficulty. The Hearts and Spades computer
  players don't use the setting.

It doesn't cover a person's own moves, or starting a second game at the same table.

Speed on a desktop PC with Jint: most moves take a few milliseconds. The slowest is a Cribbage
discard, about 20 to 25 ms. Computer moves are chosen on the UI thread on Windows and iPhone, so a
slow one holds up keys and the screen reader: keep them short. iPhone speed is not measured yet.
Apps there run JavaScriptCore without its just-in-time compiler, which a simulator may have, so it has to be timed on a real phone.

## Before this was built

JavaScript and C# were run on the same deals for all five games, and matched in rules, scoring and
every computer decision. Swift was compared by reading. `docs/rules-comparison/` has each game's
remaining differences, which are mostly wording, settings and bugs.

## Hearts, the first game

- `web/hearts/js/words.js` holds the review sentences and the status line, for the web page and the
  apps. The wording is the Windows app's, which said the most.
- `src/TheCardPlace.Play/Shared/SharedEngine.cs`, with a short `SharedHeartsEngine.cs` beside it, runs the rules for the Windows table. It
  fills in the screen's state from what the player's seat may see, so the screen already works from
  what an online table would send.
- `SharedHeartsTests` plays 40 whole games on the old and new engines together, from all four
  seats, and compares every spoken line, review sentence and computer choice, and the refusals it
  tries. They match. One refusal is known to differ and isn't tried: a pass with both a repeated
  card and a card not held, which the screen can't send.
- A computer move takes about 1 ms on a desktop PC. The first table in the packaged program took
  0.6 to 0.85 seconds, so the app warms the rules up in the background once its window is open.
- After a fault the table stops, says so, and offers a new game.
- On iOS, `ios/CardGamesKit/Sources/SharedTables` does the same job, and its `SharedHeartsTests`
  make the same 40-game comparison with the Swift rules. The app carries the scripts in `rules/`,
  copied from `web/` by `ios/project.yml` when it is built.

## Spades

- `web/spades/js/words.js` holds its review sentences, again in the Windows app's wording.
- The rules now keep the cards played this hand, in the order played, and every seat may see them.
  "Cards played" needs them on all platforms. The computer players still don't use them.
- `SharedSpadesTests`, on Windows and iOS, play 32 games on the old and new engines together and
  compare the same things as for Hearts. They match, apart from "was led" in the old Swift wording,
  which is now "were led".
- On the web it gains "Wait for me to continue", which had no wait in Hearts or Spades.

## Euchre

- `web/euchre/js/words.js` holds its review sentences, status line and turn prompt, in the Windows
  app's wording. The web page adds its own key names to the prompt.
- `SharedEuchreTests`, on Windows and iOS, play 32 games at Hard on the old and new engines together.
  They match. Easy and Normal were compared once, JavaScript against C#, for
  `rules-comparison/euchre.md`. "Cards played" counted the trick on the table twice in all three
  versions, so it was corrected in the old ones too.
- The apps start a new table for each game. `host.js` takes the games won, the game's number and the
  last dealer in `config.match`, apart from the settings, and a room never passes them on.
- The view says how many hands have been played but not what was in them, to stay small. The apps
  keep each hand's result as it ends, for their Hands played table.

## Cribbage

- `web/cribbage-multiplayer/js/words.js` holds its review sentences, status line and turn prompt, in
  the Windows app's wording. The hand and the play leave out what each card would make and score when
  the web page asks, because the web game leaves that to the player. The apps read it out.
- A new target score waits for the next game on every platform.
- `SharedCribbageTests`, on Windows and iOS, play 20 tables of two games each on the old and new
  engines together, at every skill and both targets, and compare the same things as for Hearts. They
  match.
- Hidden cards stay hidden from the screen's own state: the other hand until the count, what the
  other player threw, and the crib until it is counted.
- "Start over from the cut" is a new table, so the deal is cut for again. "Deal another game" stays at
  the same one, and the deal passes on.

## Sheephead

- `web/sheephead-multiplayer/js/words.js` holds its review sentences, status line and turn prompt, in
  the Windows app's wording.
- `SharedSheepheadTests`, on Windows and iOS, play 48 tables of seven hands each on the old and new
  engines together, at every table size and skill, with leasters, redeals and every doubler, and
  compare the same things as for Hearts. They match.
- The screen's own state holds only what the seat may know. Who the partner is, and whether the
  picker is alone, aren't in it until the jack of diamonds is played, unless the player's own hand
  gives them away. Seats and doublers work the same way.
- A picker who holds the jack of diamonds is told so during the bury. All three versions said that
  somebody else held it, so it was corrected in the old ones too.
- The events for picking, passing and burying name the player, because the Windows app announces a
  player's own moves and everybody else's under different settings.
- The apps take a new skill from the next hand, and the other rules from the next new game. The web
  takes all of them from the next hand.

## Moving a game over

1. Settle the differences listed for it in `docs/rules-comparison/`.
2. Move its review sentences out of `ui.js` into a shared file, so the apps can use them.
3. Add the game to `SharedEngine` on Windows and `SharedTables` on iOS: its state, settings and
   actions. Compare whole games with the old engine.
4. Put the app's screen on the shared rules, with its existing tests passing unchanged.
5. Time the slowest computer move on a real phone.
6. Keep the old engine for one release, then remove it.
