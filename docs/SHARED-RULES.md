# One set of rules

**Decision:** the browser games' JavaScript (`cards.js`, `game.js`, `ai.js` and `view.js` in each
game's `web/<game>/js/`) is the one copy of the rules, the computer players and what each seat may
see. Windows and iOS run those files instead of their own C# and Swift versions. Screens, focus,
speech, pace, storage and networking stay native.

**Status:** proven for the rules on their own. No app uses them yet. The C# and Swift engines stay
until each game's replacement has passed on that platform.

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

## The proof

`web/shared/tests/conformance/games.json` holds 27 seeded games across all five games, every
difficulty, and 3 to 6 players in Sheephead. Node, Jint and JavaScriptCore each play them and must
produce the same fingerprint, which covers every card, score, sentence and seat's view.

Measured on a desktop PC with Jint: most moves take a few milliseconds. The slowest was a Cribbage
discard at about 250 ms the first time and 90 ms after, so computer moves run away from the UI
thread.

## Moving a game over

1. Settle the differences listed for it in `docs/rules-comparison/`.
2. Move its review sentences out of `ui.js` into a shared file, so the apps can use them.
3. Put the app's screen on the shared rules, with its existing tests passing unchanged.
4. Keep the old engine for one release, then remove it.
