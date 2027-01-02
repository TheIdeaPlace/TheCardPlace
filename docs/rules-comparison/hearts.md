# Hearts: JavaScript, Swift and C# compared

Commits compared: TheWorkBench `b70efa9`, TheCardPlace `0ba2d71`, both clean and level with origin/main.

Paths are shortened:

- **JS**: `TheWorkBench\thecardplace\hearts\js\`. `shared\` means `thecardplace\shared\js\`.
- **Swift**: `TheWorkBench\thecardplace\ios\CardGamesKit\Sources\HeartsEngine\`. `CardCore\` is beside it. `iOS app\` means `ios\TheCardPlace\`.
- **C#**: `TheCardPlace\src\TheCardPlace.Hearts\`. `Core\` and `Play\` mean `TheCardPlace.Core` and `TheCardPlace.Play`.

## How this was checked

- **JS against C#: read and run.** A copy of the C# engine played 120 whole games (998 hands, 82,256 actions, 19 moons, 2 ties). Half were all computer play. Half were random play with illegal attempts mixed in. The real JS files replayed the same decks and actions. Legal plays, acceptance, computer choices, scores, hand points, winner, turn and hands matched every time. Only the differences below appeared.
- **Swift: read only.** There is no Swift toolchain on this PC. Every Swift claim comes from reading the source line by line beside the JS and C#.

## Result in one line

The rules, scoring and computer play are the same in all three. No difference found changes who wins from the same deal and the same plays. The differences are in randomness, data shape, wording, options and error handling.

## Differences

### Randomness

| # | Area | JavaScript | Swift | C# | Kind |
|---|---|---|---|---|---|
| 1 | Generator | Optional `rng` function returning 0 to 1, else `Math.random` (cards.js:116-119). Neither caller passes one (shared\localserver.js:194, shared\room.js:730), so web deals can't be seeded. `opts.seed` in localserver.js:42 only drives delay jitter. | `RandomSource`, SplitMix64 when seeded, system generator otherwise (CardCore\Random.swift:9-36) | The same SplitMix64. Unseeded uses `Random.Shared` (Core\RandomSource.cs:24-40) | Needs a decision: one generator and how a seed gets in |
| 2 | Shuffle draw | `floor(rng() * (i + 1))` (cards.js:119) | `next() % (i + 1)` (Random.swift:44-47, 56-64) | `Next() % (i + 1)` (RandomSource.cs:46-50, 62-71) | Needs a decision. Same Fisher-Yates loop, different index from the same raw number |
| 3 | Pack order before the shuffle | Clubs, diamonds, spades, hearts; ace down to two (cards.js:32-33, 58-64) | Clubs, diamonds, hearts, spades; two up to ace (CardCore\Card.swift:6-7, 50, 131-135) | Same as Swift (Core\Card.cs:12, 16, 20, 141-147) | Needs a decision. With 2, a seed gives a different deal in JS. Swift and C# should match each other (read, not run) |

### Actions, refusals and faults

| # | Area | JavaScript | Swift | C# | Kind |
|---|---|---|---|---|---|
| 4 | `newGame` action | None; refused as "unknown action" (game.js:498-507, run). The page makes a new table (ui.js:415, 1466-1499) | Accepted in any phase but idle; keeps config, resets scores, deal number and log ids, does not deal (HeartsGame.swift:275-279) | Same as Swift (HeartsGame.cs:134-138), but the Windows app never sends it; it builds a new state (Play\GameSession.cs:189-198) | Needs a decision. Online, it must not be open to any seat in mid-game |
| 5 | Fault flag | Returns `fault: true` (game.js:540, run). The server and local table look for `r.fatal` (shared\room.js:732, localserver.js:195) | `ActionResult.fault` (CardCore\Events.swift:63-71) | `IsFault` (Core\Events.cs:49-54) | **Bug (JS)**. A broken engine state is treated as an ordinary refusal, saved, and play goes on. Spades has the same line (spades\js\game.js:668) |
| 6 | Hand that doesn't total 26 | Scores it anyway, no moon (game.js:416-431) | Faults (HeartsGame.swift:516) | Faults (HeartsGame.cs:424) | Needs a decision. Unreachable with a full pack |
| 7 | Other self-checks | Only a catch-all `try` (game.js:513-541) | Faults for wrong seat-row counts, pack size, trick size (HeartsGame.swift:252-255, 308, 487) | Same as Swift (HeartsGame.cs:110-113, 195, 395) | Needs a decision |
| 8 | Bad pass with two faults (a repeat and a card not held) | Checks card by card, so the first problem wins (game.js:205-215) | Repeats first, then held (HeartsGame.swift:342-344) | Same as Swift (HeartsGame.cs:234-236) | Needs a decision. Reason only; refused either way. 56 cases in the run |
| 9 | Malformed action | "no game in progress", "malformed action", "unknown action", all before the seat check (game.js:505-511) | Not possible; the enum is closed | Seat check first, then "that is not something you can do in hearts" (HeartsGame.cs:114, 140-143) | Needs a decision |
| 10 | `whyNot` | Returns "not a legal card here" for a legal card; no phase, turn or held checks; adds "no such card" (game.js:362-380) | Returns nil for a legal card; checks seat, phase, turn and held (HeartsGame.swift:434-456) | Same as Swift (HeartsGame.cs:338-360) | Needs a decision. The Swift and C# contract is safer. All reasons for genuinely illegal cards match |
| 11 | Who reports a refused card | Reason alone: "you must follow clubs" (ui.js:1654-1659) | "Ace of Spades cannot be played: you must follow clubs." (iOS app\Games\Hearts\HeartsSession.swift:187-189) | Same as iOS (Play\Games\HeartsSession.cs:181-184) | Needs a decision (app text, not engine) |
| 12 | A pass that is refused | `act` turns any returned object into ok (ui.js:832-835), so a move refused on the spot is silent and the three choices are cleared (ui.js:813-818) | Choices cleared before sending, not restored (HeartsSession.swift:209-211) | Choices restored on refusal (HeartsSession.cs:211-213) | **Bug (JS)**, minor: "still waiting for the last move" and "not connected" (shared\table.js:160, 167) are never spoken. iOS keeps no choices, but its button only enables at three held cards |

### State and data shape

| # | Area | JavaScript | Swift | C# | Kind |
|---|---|---|---|---|---|
| 13 | Nobody | -1 for `winner`, `shooter`, `seatToAct` (game.js:112, 423, 475-490) | nil (HeartsGame.swift:129, 164, 291) | null (HeartsState.cs:133, 167; HeartsGame.cs:174) | Needs a decision |
| 14 | Card in data | Object `{r, s, id}` (cards.js:60) | `Card(rank, suit)`; the id is computed (Card.swift:100-117) | Struct, written to JSON as the id "QS" (Core\Card.cs:102-106, 150-166) | Needs a decision |
| 15 | Action in data | `{type:'play', card:'QS'}`, `{type:'pass', cards:[...]}` (game.js:523-527) | Enum, not Codable (HeartsGame.swift:171-181) | `{"type":"play","Card":"QS"}`, `"Cards"` (run). Same type names (HeartsState.cs:180-185) | **Bug if C# ever talks to the web server**: the key case differs. C# reading the JS form throws no error; it yields an invalid card, "0C" (run) |
| 16 | State in data | Plain JSON, camelCase. Online seats get a filtered view (view.js:93-163) | State is not Codable (HeartsGame.swift:141) | Serializes whole with PascalCase names and enum values such as "GameOver" (run) | Needs a decision |
| 17 | Hiding other hands | `View.forSeat` allowlist (view.js) | No view; the app must not draw them (ENGINES.md, state comments) | No view | Intentional platform difference (offline apps). Needed for online play |
| 18 | Occupant | 'human', 'bot' or 'away' (game.js:80-84; shared\room.js:409) | human, bot (Events.swift:75-77) | Human, Bot (Core\Events.cs:61) | Intentional platform difference. A shared engine needs 'away' |
| 19 | Names of fields | `passDir` (game.js:100); events and `nextEventId` on the state (game.js:110-111) | `passDirection`, `log` (HeartsGame.swift:145-148) | `PassDirection`, `Log` (HeartsState.cs:144-147) | Needs a decision |
| 20 | Order of a passed set | Order chosen (game.js:204-216). Also the order in `received` | Hand order (HeartsGame.swift:348) | Hand order (HeartsGame.cs:240) | Needs a decision. Changes the "You passed" and "passed you" sentences. No effect on play; hands are sorted |

### Options and defaults

| # | Area | JavaScript | Swift | C# | Kind |
|---|---|---|---|---|---|
| 21 | Points target choices | 50, 100 (hearts\index.html:375-376) | 50, 100 (iOS app\Games\Hearts\HeartsTableView.swift:45-46) | 50, 75, 100, 150 (Play\GameKind.cs:67) | Needs a decision. **Changes when a game ends** if chosen. Default is 100 everywhere |
| 22 | Target type | Any positive number; text such as "50" falls back to 100 (game.js:410-413, run) | Int; 0 or less gives 100 (HeartsGame.swift:222-224) | Same as Swift (HeartsGame.cs:79-80) | Needs a decision (fractions are possible in JS) |
| 23 | Missing config or names | No default names; a missing name is `undefined`, and no config throws (game.js:74-79) | North, East, South, West; then "Seat N" (HeartsGame.swift:29-31, 198) | Same as Swift, and accepts null names (HeartsState.cs:16; HeartsGame.cs:43, 51) | Needs a decision |
| 24 | Names the app uses | Typed name or "MyPlayerName", then East, South, West (ui.js:1467, 1487). Online "Seat 1" to "Seat 4" (ui.js:1276) | "Player", then Ruth, Marta, Dale (iOS app\Shared\AppSettings.swift:16, 80-90) | Same as iOS (Play\Settings.cs:29, 66) | Needs a decision. AppSettings.swift:79 says this is "the same list the browser games use"; for hearts it isn't |
| 25 | Occupants option | None. Tables set it on the state | None; seat 0 is always human (HeartsGame.swift:199) | `Occupants` (HeartsState.cs:25-29; HeartsGame.cs:52) | Intentional platform difference |
| 26 | Difficulty | Always 'hard' (ui.js:1278, 1489); never read by ai.js | Engine default hard (HeartsGame.swift:30), app default normal (AppSettings.swift:19); never read | Same (HeartsState.cs:20; Settings.cs:122); never read | No effect today. Needs a decision: whether hearts gets real levels |
| 27 | "Wait for me to continue" | Offered, but becomes 0 delay (ui.js:1476, 1491), with no Continue button in hearts | Waits (iOS app HeartsSession.swift:286-289) | Waits (Play\GameSession.cs:316-320) | **Bug (JS)**. The slowest setting plays at the fastest speed. Spades does the same (spades\js\ui.js:1588) |
| 28 | Pause before a computer pass | Yes; every computer move waits (shared\localserver.js:151-172) | No; plays only (HeartsSession.swift:286) | No (HeartsEngine.cs:28-29) | Needs a decision |

### Computer players

| # | Area | JavaScript | Swift | C# | Kind |
|---|---|---|---|---|---|
| 29 | `decide` for a seat that has already passed | Returns another pass, which is then refused (ai.js:195-198) | nil (HeartsAI.swift:24) | null (HeartsAI.cs:29) | Needs a decision. Not reached in normal play |
| 30 | `decide` return type and `act` | Card ids; also `act(state)`, which finds the seat, plays and throws if refused (ai.js:206-217) | An action; takes an `rng` it never uses (HeartsAI.swift:20) | Same as Swift (HeartsAI.cs:23) | Needs a decision |

### Events

| # | Area | JavaScript | Swift | C# | Kind |
|---|---|---|---|---|---|
| 31 | Extra event fields | `play` has `seat` and `card` (id); `trick` has `seat` and `points`; `moon` has `seat`; others have none (game.js:350, 394-396, 434) | Every event has `seat`, `cards`, `audience`; pass, lead and winner lines name a seat; no `points` (HeartsGame.swift:351-388, 477, 497, 553) | Same as Swift (HeartsGame.cs:243-284, 384, 406, 471) | Needs a decision |
| 32 | End of hand | "Hand 1 over. North 13, East 4, South 4, West 5." (game.js:446-449) | Same as JS (HeartsGame.swift:543) | "Hand 1 over. This hand, North 13, East 4, South 4 and West 5. Scores, North 13, East 4, South 4 and West 5." (HeartsGame.cs:457-459) | Needs a decision. C# comment says it's deliberate |
| 33 | End of game | Winner or tie line only (game.js:458-460) | Same as JS (HeartsGame.swift:552-556) | First adds "North and South reached 100, so the game is over." (HeartsGame.cs:468-469) | Needs a decision, with 32 |
| 34 | Tie of three or four | "A and B and C" (game.js:460) | "A, B and C" (HeartsGame.swift:555) | "A, B and C" (HeartsGame.cs:473) | **Bug (JS)**, wording. Read, not run. A two-way tie matches |
| 35 | New game | No event | "New game. Every score is back to nothing." (HeartsGame.swift:278) | Engine has the same line (HeartsGame.cs:137), but the app logs "New game." (GameSession.cs:197) | Needs a decision, with 4 |
| 36 | Room messages | `note` and `vb` exist for the server (game.js:565-566). `vb` here returns the **name**, but the server adds it after the name to get " has" (shared\room.js:414-416) | None | None | **Bug (JS)**. Online players hear "BoBo stopped responding." rather than "Bo has stopped responding." (run). Spades has the same two-argument `vb` (spades\js\game.js:183) |

### Review and status sentences

JS review text is in ui.js. Swift and C# keep it in the engine.

| # | Area | JavaScript | Swift | C# | Kind |
|---|---|---|---|---|---|
| 37 | Hand | "Clubs: Queen, Ten and Four." (ui.js:223-239) | "Three clubs: Queen, Ten and Four." (HeartsReview.swift:29-40) | Same as Swift (HeartsReview.cs:31-44) | Needs a decision |
| 38 | Trick | "Clubs was led." (ui.js:247) | "Clubs was led." (HeartsReview.swift:47) | "Clubs were led." (HeartsReview.cs:53) | Needs a decision |
| 39 | Cards played | Tricks, hearts broken, queen (ui.js:285-292) | Adds "Played so far: ..." by suit and a high hearts sentence (HeartsReview.swift:79-111) | Same as Swift (HeartsReview.cs:84-123) | Needs a decision |
| 40 | Cards played, queen in the current trick | Says "is still out": only looks at finished tricks (ui.js:288) | Says "has gone": counts the table (HeartsReview.swift:85-89) | Same as Swift (HeartsReview.cs:91-95) | **Bug (JS)** |
| 41 | Who is here | Every human is "you" (ui.js:306-310) | The seat asked is "you", others "a person" (HeartsReview.swift:123-126) | Same as Swift (HeartsReview.cs:136-138) | **Bug (JS)**. Online, every person is read as "you" |
| 42 | Status, passing | "Choose three cards to pass left. 0 of 3 chosen." (ui.js:338-340) | "Choose three cards to pass to the left." (HeartsReview.swift:138-139) | Same as Swift (HeartsReview.cs:153-154) | Needs a decision |
| 43 | Status, your turn to follow | "Your turn. Clubs was led." (ui.js:344-345) | "Your turn. West led the Two of Clubs." (HeartsReview.swift:142-144) | Same as Swift (HeartsReview.cs:158-162) | Needs a decision |
| 44 | Status, tie | "The game is over." (ui.js:356) | "The game is over. Tied on 27: A and B." (HeartsReview.swift:154-156) | Same as Swift (HeartsReview.cs:171-173) | Needs a decision |
| 45 | Status, before the deal | Empty (ui.js:358) | "Choose Start to deal the first hand." (HeartsReview.swift:132) | Same as Swift (HeartsReview.cs:146) | Needs a decision |

## A problem all three share

**"Points so far" is wrong while the queen of spades is on the table.** Fixed on the web and Windows: it now says "The queen of spades is in this trick" (`words.js`). The iPhone says it too, now that Hearts there uses the shared rules. As first compared, all three looked only at finished tricks, so they say "The queen of spades has not been played" when she has just been played to the current trick (ui.js:261-265; HeartsReview.swift:68-72; HeartsReview.cs:74-77). In Swift and C#, "Cards played" says "has gone" at the same moment, so the two reviews contradict each other.

## Confirmed identical

Run for JS and C#, read for Swift, unless noted.

- Four seats, 13 cards each, dealt in blocks of 13 from the top: seat 0 first.
- Pass directions: left, right, across, hold, by deal number. Offsets 1, 3, 2, 0. All four passes swap at once.
- The two of clubs leads the first trick. Play goes up by seat number. The trick winner leads.
- Follow suit. No hearts or queen of spades on the first trick unless that's all you hold. Hearts can't be led until broken, unless you hold only hearts. Any heart played breaks them; the queen doesn't.
- Every refusal reason for a genuinely illegal play, and every pass refusal except the order in 8.
- Heart 1, queen 13. Moon: shooter 0, everyone else 26, with no option to subtract instead.
- The game ends when anyone reaches the target. The lowest score wins. A tie for lowest ends the game with no winner and no extra hand.
- All computer choices, for passing and play, including how ties between cards break. The computer uses no randomness and no other seat's hand.
- Randomness is used only in the shuffle, once per deal.
- Card ids ("QS", "TD"), card names, short text, the empty role, hand sort order.
- Event ids start at 1 and go up by 1. "You passed" and "passed you" go only to that seat.
- These lines: deal, pass prompt, "has passed", two of clubs, "Hearts are broken.", plays, tricks, moon, winner. Also last trick, scores, play order, and points so far.
- `canDeal` is true only between hands. `start` is accepted only before the first deal. Any seat may send either.
- How-to-play text: Swift and C# strings match exactly. The web page says the same, with lists and emphasis (read).

## What the JS engine depends on

`cards.js`, `game.js`, `ai.js` and `view.js` all ran in a bare Node `vm` context with no `window`, no console and no browser objects.

- **Global object**: each file is a plain script that attaches to `SH` on `window` if there is one, else `globalThis`. No imports or exports.
- **Load order**: cards, then game, then ai. `game.js` reads `SH.Cards` at load (game.js:60). `ai.js` reads `SH.Cards` and `SH.Game` (ai.js:38-39). `view.js` reads `SH.Game` only when called (view.js:109).
- **Math.random**: one use, the shuffle's default (cards.js:117). Pass `rng` as the fourth argument to `applyAction` to replace it. The current callers don't.
- **Timers, clock, DOM, storage, network**: none in these four files. Timers are in `shared\localserver.js` and `shared\table.js`. The server injects its clock and alarms into `shared\room.js`.
- **Language level**: no `let`, `const`, classes, arrow functions or template strings. It should suit JavaScriptCore on iOS and an embedded engine on Windows, but neither was tried.
- **State**: plain data, changed in place, and it survives JSON. Cards are shared objects, but the code compares ids and suits, so copies work.
- **Gaps for a shared engine**: review and status text is inside `ui.js`, tied to page variables (`state`, `mySeat`, `selected`), so it has to move out. `config.js` is only the game name and server address.
