# Cribbage: JavaScript, Swift and C# compared

TheWorkBench at b70efa9, TheCardPlace at 0ba2d71, both clean. Nothing in either repo was changed.

Path shorthand:

- **JS**: `TheWorkBench/thecardplace/cribbage-multiplayer/js/` (`game.js`, `ai.js`, `cards.js`, `view.js`, `ui.js`)
- **Swift**: `TheWorkBench/thecardplace/ios/CardGamesKit/Sources/CribbageEngine/` (`CribbageGame.swift` is "Game.swift", and so on). `Card.swift`, `Events.swift` and `Random.swift` are in `Sources/CardCore/`. "iOS Session" is `ios/TheCardPlace/Games/Cribbage/CribbageSession.swift`.
- **C#**: `TheCardPlace/src/TheCardPlace.Cribbage/` (`CribbageGame.cs` is "Game.cs", and so on). `Card.cs`, `Events.cs`, `Engine.cs` and `RandomSource.cs` are in `src/TheCardPlace.Core/`. "Win Session" is `src/TheCardPlace.Play/Games/CribbageSession.cs`.

## Result

The rules, the scoring and the computer player are the same in all three engines. No difference inside the three engines changes who wins a given deal. The one difference that can change a game's result is in the calling code: when a new target score takes effect (row 1).

## How it was checked

- **JS and C#: run against each other.** 240 complete two-game sessions (48,683 actions) on all three difficulties and both targets, with names "You" and "Kim". The JS was given C#'s generator, pack order and random picks, so both dealt the same cards. After every action the phase, turn, dealer, count, scores, hands, crib, starter, games won, skunk, audit problems and event text were compared, and the computer's choice was compared every time. In 24 sessions, every illegal action tried was also compared for refusal and wording. `ui.js`'s review functions were run unmodified for both seats at every step.
- **Swift: by reading only.** No Swift code was run. Swift and C# were read line by line against each other and match, except for the rows below. Anything said about Swift at run time is from reading.
- The scripts are in `audit\crib-check\` (`cs\Program.cs`, `js\cmp.js`, `js\extra.js`, results in `out.txt`).

## Which version the native engines came from

**The current web game, not the retired `Cribbage/game.js`.** Both say so (Swift AI.swift:3, C# AI.cs:6), and the code agrees:

- They have the current game's phases, `runStart`, separate discards and stepped count. The retired game has `PAUSE_31`, `PAUSE_GO` and `PAUSE_BEFORE_COUNT` (Cribbage/game.js:279, 409, 461) and counts everything in one call (464).
- They have the honest computer player that prices unseen cards. The retired game's computer looks at the player's hand (Cribbage/game.js, `selectBestPlayCard`, from 687) and has no difficulty levels.
- The retired game is fixed at 121 and never reports a skunk (`checkForWinner`, 509).

The C# is a port of the Swift, not of the JS: its ENGINES.md:7-12 says Swift wins where they disagree.

## Settled since

Cribbage on every platform now runs the JavaScript rules, so the rows about the engines no longer
apply. What was decided for the ones a player could notice:

- **Row 1:** a new target takes effect from the next game everywhere. That also ends row 2.
- **Rows 4, 5, 6, 7, 8 and 9:** the Windows wording and order are used everywhere.
- **Rows 12 and 13:** not changed. The apps read what each card would make and score, and the web
  leaves it to the player.
- **Rows 3, 15, 38 and 44:** not changed. Each platform keeps its own way of starting over, its own
  key names in the prompts and its own way of choosing names.
- **Last count on iPhone:** starting over after a finished game now clears it, as on Windows. It used
  to keep the finished game's last count until the next one.

## Differences

| # | Area | JavaScript | Swift | C# | Kind |
|---|---|---|---|---|---|
| 1 | **When a changed target score applies** (changes results) | Next hand, even in the middle of a game. Single player only (ui.js:427, RULE_FIELDS 233). | "Deal another game" keeps the old target: only difficulty is copied (iOS Session:359-366). Only "Start over from the cut" or New game reads it (376, 379). The settings footer says "Takes effect from the next game" (CribbageTableView.swift:179). | Next game: copied when dealing from game over (Win Session:376-377). | **Bug** in iOS (footer is false). **Bug** in JS, see row 2. C# has the sensible rule. |
| 2 | **Winner check after the target is lowered** | `checkWinner` tests seat 0 first, whoever just scored (game.js:555-559). With row 1, if both are already past the new target, seat 0 wins at the next point. Forced with scores 70 and 90 and a new target of 61: the wrong player won 142 of 300. | Same loop (Game.swift:594-597), but not reachable: the target can't change mid-game. | Same loop (Game.cs:416-422), not reachable. | **Bug** in JS, caused by row 1 |
| 3 | `newGame` action | None. Unknown actions are refused (game.js:1118-1125). Another game is `nextHand` from `gameOver`. | Has `newGame`: back to idle with a fresh cut for deal (Game.swift:239-241, 404-406, 498-529), as well as `nextHand`. | Same as Swift (Game.cs:203-205, 309-342). | Needs a decision. It changes who deals first: after `nextHand` the deal passes on; after `newGame` it is cut for. |
| 4 | New game line when "You" deal | "…and You deals." No verb agreement (game.js:358-359). | "…and You deal." (Game.swift:445-446) | "…and You deal." (Game.cs:253-254) | **Bug** in JS |
| 5 | Order of two pairs in a count | `Object.keys` order (game.js:238-240): 2 to 9 ascending, then ace, ten, jack, queen, king in the order held. "A pair of sevens for two, a pair of aces for two." | Ascending, ace first (Scoring.swift:109-111) | Ascending, ace first (Scoring.cs:104-106) | **Bug** in JS, wording only. 155 of 8,999 counts. Totals agree. |
| 6 | First letter of the breakdown in a count | Lower case after a full stop: "…Queen of Spades. fifteen for two" (game.js:801-803, 813-815, 825-827) | Capital (Game.swift:734-735, 757-758) | Capital (Game.cs:565-566, 590-591) | **Bug** in JS, wording only. Also heard from the Last count key. |
| 7 | Numbers as words | Words to 29, then digits (game.js:193-199): "You need 99 more" | Words to 99 (Cards.swift:83-96): "You need ninety-nine more" | Words to 99 (Cards.cs:94-106) | Needs a decision |
| 8 | Refusal: card too big | "it would take the count to 35, past thirty-one" (game.js:625-626) | "…to thirty-five, past thirty-one" (Game.swift:336-338) | Same as Swift (Game.cs:130-132) | Needs a decision |
| 9 | Refusal: same card twice, or a card not held, in the discard | "those cards could not be thrown" for both (game.js:1152-1153; tests at 462, 471) | "choose two different cards"; "the X is not in your hand" (Game.swift:375-378) | Same as Swift (Game.cs:173-175) | Needs a decision. The native wording is clearer. |
| 10 | Refusals for malformed input | "no game in progress", "malformed action", "unknown action", "no card given", "that is not a card" (game.js:1123-1125, 1158, 621) | Not possible: typed actions | "that is not a cribbage action" for null or unknown (Game.cs:207-210) | Intentional. A shared engine fed by the network needs the JS checks. |
| 11 | Internal failure | Any exception is caught and returned as `fatal: true` with `error` (game.js:1184-1200) | `.faulted(reason)` from specific checks (Game.swift:352-354, 437, 534, 558, 699, 726). A trap is not caught. | `Faulted` from the same checks (Game.cs:149, 244, 348, 373, 528, 556). Exceptions are not caught. | Intentional; field names differ (row 20) |
| 12 | **Hand review (H) during the play** | Card names, plus "too big to play". The sums were removed on purpose (ui.js:1096-1104, and the comment in `renderHand`). | "Three of Hearts, worth three, makes three, and scores…" (Review.swift:95-107) | Same as Swift (Review.cs:98-113) | Needs a decision. It gives the player information the web game withholds. |
| 13 | **The play review (T) on your turn** | Says only that you must say go (ui.js:1131-1140; comment: "the shopping list of best moves does not") | Adds "You could score fifteen for two with the Nine of Spades." (Review.swift:137-143) | Same as Swift (Review.cs:144-152) | Needs a decision, with row 12 |
| 14 | Card label | Name, then "cannot be played, …" or "for review, …", then "card 1 of 4" (ui.js `renderHand`, from 1592). No sums. | `cardLabel` includes worth, makes and scores (Review.swift:49-64), but the iOS table doesn't use it: it builds labels from `describe` (iOS Session:72-99). | Same function (Review.cs:54-67), also unused by the Windows table (Win Session:84-105). | Needs a decision. Unused native code that contradicts both apps. |
| 15 | Prompts | Name keys: "Press N to count it.", "Press H to hear your six.", "Press N or Enter on Deal the next hand." (ui.js:1039-1061) | No keys (Review.swift:237-255). Adds an idle prompt. Game over: "Start a new game, or deal to play another." | Same as Swift (Review.cs:248-270) | Intentional platform difference |
| 16 | Status before the game starts | Empty (ui.js `renderStatus`, 1268) | "Cribbage, playing to 121. Start the game to cut for deal." (Review.swift:261-262) | Same as Swift (Review.cs:278-279) | Intentional. The other six phases are identical. |
| 17 | Reviews only one side has | Who is here with connection state (1214), Repeat (say, 1068-1080), written transcript (game.js:994-1071) | Play order (Review.swift:211-220). No transcript in the engine. Who is here is in the session, and is shorter. | Play order (Review.cs:217-228). No transcript in the engine. | Needs a decision: a shared engine should have one set |
| 18 | Short event text | `textPlain` on deal, hand, discard, starter, score, play and go events, for "Counts as totals" (game.js:408, 413, 488, 505, 540, 719, 758; used at ui.js:480) | None | None | Needs a decision. Note that JS count events have no `textPlain`, so that setting doesn't shorten the count itself. |
| 19 | Transcript "Dealer" line | "X's deal was previous; crib belonged to Y", where Y is whoever counted last (game.js:1029-1030). Names the wrong crib owner when the game ends before the dealer counts (confirmed by running it), and never says who dealt. | No transcript | No transcript | **Bug** in JS |
| 20 | Result of an action | `{ok, reason, fatal, error}` | `ActionResult(ok, reason, fault)` (Events.swift:63-71) | `ActionResult(IsOk, Reason, IsFault)` (Events.cs:49-54) | Needs a decision (one wire shape) |
| 21 | Action shape | `{type:'play', card:'5H'}`, `{type:'discard', cards:[…]}` | Enum cases holding `Card` values; not Codable (Game.swift:224) | JSON has the same `type` names, but the fields are `Card` and `Cards` with capitals (Types.cs:179-211; no naming policy in Engine.cs:53-58) | Needs a decision. C# JSON is **not** accepted by the JS engine as is. |
| 22 | State shape | camelCase, lower-case phase names, cards as `{r, s, id}`, -1 for no dealer, winner or last player (game.js:68-115) | Typed structs, `nil` for none, phase raw values match JS, state not Codable (Game.swift:158-222) | PascalCase JSON, `IsGameOver`, phases as "CutForDeal", cards as "5H", null for none (Types.cs:105-177) | Needs a decision |
| 23 | Cards inside records | Discards, `dealt`, `cutForDeal.cuts` and history hold id strings; count records keep only the total (game.js:428, 479, 851-868) | `Card` values; count records keep the full breakdown (Game.swift:533-537, 779-791) | `Card` values, full breakdown (Game.cs:346-352, 610-638) | Needs a decision |
| 24 | Result when the game ends mid-hand | No `counts` (game.js:571-574) | Includes the counts so far (Game.swift:608-610) | Includes them (Game.cs:432-433) | Needs a decision. Nothing shown differs: the headline for a finished game doesn't use them. |
| 25 | Skunk value | `'skunk'` or `'double skunk'` (game.js:565-566) | `.skunk`, `.doubleSkunk` with `.words` (Game.swift:91-94) | `Skunk`, `DoubleSkunk` with `Words()` (Types.cs:69-74) | Representation only. Same boundaries. |
| 26 | Parts of a score | `kind: 'fifteens'`, `text`, `rank`, `length`; pegging parts are plain strings (game.js:229-234, 647-680) | `kind: .fifteen`, `label`, `count`; pegging parts are typed, with `.thirtyOne` (Scoring.swift:5-24, 239-276) | Same as Swift (Scoring.cs:7-18, 257-295) | Needs a decision |
| 27 | Event kinds | `cut` (the cut and the starter), `hand` (private), `result`, `error` (audit failure) | `.deal`, `.you`, `.game`, `.info` for the same events (Game.swift:417, 492, 539, 561, 611, 788) | Same as Swift (Game.cs:222, 303, 354, 377, 434, 634) | Needs a decision. Order, number and audience of events are identical. |
| 28 | Event fields | Score: `player`, `points`, `phrase`. Play: `player`, `card`, `count`. (game.js:539, 718) | `seat` and `cards` on most events; no points, phrase or count (Events.swift:7-33) | Same as Swift (Events.cs:16) | Needs a decision. The web's large score call needs `phrase` (ui.js:494). |
| 29 | Event ids | Start at 0. `eventsFor` removes `id` and `audience`, so gaps can't reveal a private event (game.js:120-157). | Start at 1. `events(for:since:)` returns them (Events.swift:37-57). | Same as Swift (Events.cs:23-42) | Intentional while native is single player. A shared engine must keep the JS behavior for online play. |
| 30 | Hiding other players' cards | `view.js` builds a per-seat view from an allowlist (78-200) | No view. The session has the whole state. | No view | Intentional today; needed by any shared engine used online |
| 31 | Who can sit in a chair | human, bot, away (game.js:57-61; away is set by the room) | human, bot (Events.swift:75-77) | Human, Bot (Events.cs:61) | Intentional; needs `away` for online play |
| 32 | Nobody to act | `seatToAct` returns -1 (game.js:1106-1114) | `nil` (Game.swift:303-310) | `null` (Game.cs:96-102) | Representation only |
| 33 | `decide` for a seat that isn't due | Answers for any seat (ai.js:200-214). During the discard, seat 1 can be asked before seat 0 has thrown. | `nil` unless `seatToAct` is that seat (AI.swift:155-156) | `null`, the same (AI.cs:180-182) | Needs a decision. No effect today: all three callers ask only the seat due. |
| 34 | A refused or missing computer move | `act` throws (ai.js:221-232), and the room reports a fault | Returns the seat and the refusal (AI.swift:175-182) | Same as Swift (AI.cs:202-209) | Needs a decision |
| 35 | Random generator | `Math.random`, never seeded. `shuffle` takes an `rng` but no caller passes one (cards.js:93-100; game.js:377, 426; ai.js:148-152). | `RandomSource` passed in: system or seeded SplitMix64 (Random.swift:9-51) | The same generator (RandomSource.cs:9-54) | Needs a decision. JS games can't be replayed from a seed. |
| 36 | Pack order before the shuffle | Clubs, spades, hearts, diamonds; ace to king (cards.js:31-32, 60-68) | Clubs, diamonds, hearts, spades; two to ace (Card.swift:129-135) | Same as Swift (Card.cs:141-147) | Needs a decision. Same odds, but one seed would deal different cards. |
| 37 | Random pick from a range | `floor(random * n)` (cards.js:96, ai.js:149) | `next() % n` (Random.swift:44-47) | `Next() % n` (RandomSource.cs:46-50) | Needs a decision, with row 35. Any bias is negligible. |
| 38 | Player names | `createGame` needs `config.names` and has no defaults (game.js:51-56). Web default is "MyPlayerName", up to 16 characters, against a random name from 24 (ui.js:34-45, 228, 347-350). | Engine default "You" and "Ruth", and fills in missing names (Game.swift:12, 254-256). App default is "Player" against the first of 8 names, so normally Ruth (AppSettings.swift:16, 80-90). | Same engine defaults (Types.cs:10, Game.cs:23). App the same as iOS (Settings.cs:29, 66-79). | Needs a decision |
| 39 | Bad config values | Target missing or 0 becomes 121 (game.js:557). Missing difficulty becomes normal (ai.js:147); an unknown one plays as hard, because neither random branch matches (148-153). | Target used as given (Game.swift:596). Difficulty is an enum. | Same as Swift (Game.cs:419) | Needs a decision (the shared engine should validate) |
| 40 | Config object | Kept by reference, with every web setting in it (game.js:69, ui.js:378-380) | Copied; three fields | Copied; three fields (Game.cs:17-22) | Intentional |
| 41 | `pointWords` above ten | "11 points" (game.js:176-180) | "eleven points" (Cards.swift:99-101) | "eleven points" (Cards.cs:109) | Wording only. The web game never calls it. |
| 42 | Capitalizing a possessive | First UTF-16 unit, full uppercase (game.js:174) | First character, full uppercase (Game.swift:284-287) | One `char`, simple uppercase (Game.cs:76) | Trivial. Only for names such as one starting with "ß". From reading; not run. |
| 43 | Audit: a card that isn't in the pack | Reported (game.js:892) | Not possible | Not possible | Intentional (typed cards) |
| 44 | Abandoning a game part way | Back to setup; a new state with no games won (ui.js:395-416) | New state, keeps games won and the game number (iOS Session:378-385) | Same as iOS, also after a finished game (Win Session:39-61) | Needs a decision |

Kinds: rows 1, 2, 4, 5, 6 and 19 are bugs (six rows; one of them, row 1, covers both iOS and JS).

## The same in all three, but worth deciding before sharing

- **Skunk lines.** To 121, a skunk is a loser on 60 or less and a double skunk 30 or less. The usual American rule is under 91 and under 61. To 61, the lines here are 30 and 15. Skunks are reported and count as one game in all three. JS game.js:565, Swift Game.swift:601, C# Game.cs:426.
- **"Ruth needs no."** At the end of a game the Scores review says "You need no more; Ruth needs no." ui.js:1147, Review.swift:164, Review.cs:171.
- **Name "You" heard from the other chair.** "You’s crib", "You needs 99". It can only be heard online, by someone whose opponent is named "You".
- **The player out of cards still says go** after each card the other player lays. It costs an extra step each time but never changes the score.

## Confirmed identical

Game play, computer choices and event text: JS and C# by running them, Swift by reading. Seat 1 throwing before seat 0, app defaults and the help text: by reading in all three.

- Two players only, six cards dealt one at a time starting with the non-dealer, two thrown each.
- Cut for deal: one pack, lower run order deals, ties cut again, either seat may cut, and the first hand is dealt straight after.
- Discards: separate, in either order, private until the hand ends; the crib forms when both are in, seat 0's cards first.
- Starter from the top of the remaining pack; his heels is two for the dealer and can win the game.
- Legal plays, the 31 limit, no go while a card can be played, one for the go, two for 31, one for the last card but not as well as 31, and who leads after a reset.
- Pegging: fifteens, 31, pairs to four of a kind, runs in any order, and no look back across a reset.
- Hand and crib totals: fifteens, pairs, multiple runs, four and five card flushes, five only in the crib, and his nob.
- Counting order (non-dealer, dealer, crib), each by the seat that owns it, with the game ending the moment someone reaches the target.
- The deal passes after every hand, including one that ends the game. Scores are not capped at the target.
- The computer: every weight, both random rates (35% easy, 12% normal, none hard), the tie-break (first found) and the order random numbers are used. Discards and crib choices ignore difficulty. Every choice matched.
- Where randomness is used: one shuffle per cut, one per deal, and up to two draws per computer play when it has more than one legal card.
- Options: target 121 or 61, default 121; easy, normal, hard, default normal. Default pace is Relaxed (4 seconds) in all three apps.
- Card ids ("TD", "5H"), card names, the hand's sort order and suit order within a rank.
- All other event sentences, refusal reasons, and the dealer and crib, cards played, hand summary and idle reason reviews.
- The help text has the same content; native turns the web's lists into sentences.

## What the JS engine needs from its surroundings

For `cards.js`, `game.js`, `ai.js` and `view.js`:

- **A global object.** Each file is a plain script that adds to `SH` on `window` if there is one, otherwise `globalThis` (last line of each). They are not modules and export nothing.
- **Load order:** cards, game, ai. `game.js` and `ai.js` read `SH.Cards` and `SH.Game` when they load. `view.js` needs neither.
- **`Math.random`:** three places (cards.js:94 for every shuffle, ai.js:148-149, ai.js:151-152). This is the only outside input. To seed it, pass a generator through `applyAction`, `doCut`, `newHand` and `chooseCard`.
- **No browser APIs, timers, dates, storage, network or `crypto`.** Timing is in `ui.js` (`setTimeout`, 557) and in the room's alarms.
- **Standard language only:** `JSON`, `Object.keys`, array methods, and no ES6 syntax in the four files. They ran unchanged in Node from `vm.runInThisContext`, and the Cloudflare Worker imports them for their side effects (worker/src/index.js:21-24). JavaScriptCore and a .NET JavaScript engine should run them too, but that was **not tested**.
- **State is plain JSON data** changed in place. Within a hand, cards are compared by object identity (game.js:476, ai.js:106, 188), so a card must come from the state's own hand, not from a parsed copy.
- **Events and history grow for the whole session** and are never trimmed by the engine.
- `config.js` (the server address) is for the network code. The engine doesn't use it.
