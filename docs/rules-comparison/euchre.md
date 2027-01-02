# Euchre: JavaScript, Swift and C# compared

Read at TheWorkBench `b70efa9` and TheCardPlace `0ba2d71`. Neither repo was changed.

## How this was checked

- All three engines were read line by line, side by side.
- JavaScript and C# were also run against each other. Both got the same random number stream (SplitMix64), the same deck order and the same integer-draw rule; those are the substitutions D1 to D3 below describe. Nothing else in the JavaScript was altered.
- The run: 144 matches of two games each, 89,091 actions, every difficulty, target, stick the dealer and go alone setting. It included lone hands, dealers sitting out and hands thrown in.
- Every computer decision, event sentence, audience and score matched, except for the differences listed here. Review text was compared for all four seats after every action (356,364 sets). 615,104 accept-or-refuse probes were compared, covering orders, passes, calls and every card.
- **Swift was read, not run** (no Swift toolchain was used). Statements about it rest on source comparison.
- App-level behavior (iOS and Windows sessions, browser UI) was read, not run.
- `"textPlain"` and `playHint` were read, not compared by the run.

## Paths used in the references

- JS: `TheWorkBench\thecardplace\euchre\js\` (`game.js`, `ai.js`, `cards.js`, `view.js`, `ui.js`)
- Swift: `TheWorkBench\thecardplace\ios\CardGamesKit\Sources\EuchreEngine\` (`EuchreGame`, `EuchreAI`, `EuchreCards`, `EuchreReview`) and `...\CardCore\` (`Card`, `Random`, `Events`). `Session` is `ios\TheCardPlace\Games\Euchre\EuchreSession.swift`; `AppSettings` is `ios\TheCardPlace\Shared\AppSettings.swift`.
- C#: `TheCardPlace\src\TheCardPlace.Euchre\` and `TheCardPlace.Core\`. `Session`, `GameSession`, `Settings` and `GameKind` are in `TheCardPlace\src\TheCardPlace.Play\`.

## Settled since

Euchre on every platform now runs the JavaScript rules, so the rows about the engines no longer
apply. What was decided for the ones a player could notice:

- **D17, D18, D35, D38 and D40:** the Windows wording is used everywhere.
- **D6, D9, D16, D37 and D42, and "Cards played" counting a card twice:** fixed.
- **D34:** a new game says the opening sentence, and not the games won.
- **D7, D8, D14, D32, D39, D41, D43 and D46:** not changed. Each platform keeps its own way of
  starting over, choosing names and showing the end of a hand. The web keeps its shorter
  announcements and its own reasons for a card that can't be played outside your turn.

## Differences

| # | Area | JavaScript | Swift | C# | Kind |
|---|---|---|---|---|---|
| D1 | Random generator | `Math.random`, cannot be seeded. `shuffle` takes an rng but `deal` never passes one (cards.js:137-138, game.js:200, 246; ai.js:118-120, 404-408) | `RandomSource` passed in; SplitMix64 when seeded (Random.swift:21-36) | Same as Swift (RandomSource.cs:18-40) | needs a decision (recommend an injected, seedable rng) |
| D2 | Random integers | `floor(r * n)` (cards.js:140, game.js:246, ai.js:405, 408) | `next() % n` (Random.swift:44-47) | `Next() % n` (RandomSource.cs:46-50) | needs a decision. Same stream gives different cards |
| D3 | Unshuffled deck order | Clubs, spades, hearts, diamonds; ace down to nine (cards.js:33-34, 60-66) | Clubs, diamonds, hearts, spades; nine up to ace (EuchreCards.swift:21-24, Card.swift:7, 133-135) | Same as Swift (EuchreCards.cs:34-37, Card.cs:12, 20, 143-147) | needs a decision. Same seed gives a different deal |
| D4 | Game over phase | Stays `handOver` with `gameOver: true` (game.js:603-608) | Separate `.gameOver` phase (EuchreGame.swift:873-875) | Separate `GameOver` phase (EuchreGame.cs:642-645) | needs a decision |
| D5 | Starting the next game | `nextHand` resets the scores and deals at once (game.js:237-242, 1031-1033). `canDeal` is true (923-925) | `nextHand` refused: "the game is over — start a new game" (346). Needs `.newGame`, then `.start` (350-353, 600-628). `canDeal` is false (407) | Same engine rule (EuchreGame.cs:62-70, 126, 338-368). The Windows app never uses `NewGame`; it builds a new state and carries over the record (Session:44-49, 59-65) | needs a decision |
| D6 | Game number | Raised as the game ends, **before** the hand is recorded (game.js:617, 619). The last hand of game 1 is filed under game 2, and Score says "Game 2" about the finished game 1 (644, 824; ui.js:1432) | Raised by `newGame` (604), so the last hand is filed correctly (884, 893) | Same as Swift (343, 654, 665); the app adds 1 itself (Session:64) | **bug (JavaScript)**, confirmed by running |
| D7 | Changing rules mid-game | Target, stick the dealer, go alone and skill all take effect at the next deal, offline only (ui.js:261, 471) | Only skill, at the next hand (Session:346). Rules wait for a new game (359, 365) | Same as iOS (Session:375, 38-42) | needs a decision. Can change who wins |
| D8 | New game part way through | Back to setup; games won start again from zero (ui.js:433-456, 419) | Games won and game number kept, dealer drawn again (Session:362-370) | Same as iOS (Session:59-65) | needs a decision |
| D9 | Event replay after a finished game (app) | Cursor kept (table.js:127-134) | `lastEventId = 0` is set, but engine `newGame` keeps the log (Session:360, 399-401; EuchreGame.swift:600-628), so the next drain logs and speaks the whole finished match again | Cursor reset with a new state and a new log, so no replay (GameSession.cs:195-196) | **likely bug (iOS app)**, from reading; not run |
| D10 | Missing config values | None filled in. Missing `names` throws (game.js:41). Missing `allowAlone` means off in the engine (308) but on to the AI (ai.js:176, 211) and the transcript (799). Unknown skill gets normal bid noise but no random plays (ai.js:117-121, 404-409) | Defaults and padding to four names (EuchreGame.swift:34-46, 307-309) | Same (EuchreState.cs:19-26, 45-57) | bug (JavaScript, latent): the UI always supplies these |
| D11 | Zero or negative target | 0 becomes 10; a negative number is used as it is (game.js:576) | 0 or less becomes 10 (43) | 0 or less becomes 10 (EuchreState.cs:53) | bug (JavaScript, latent): the UI cannot produce it |
| D12 | Config ownership | Kept by reference, changed by the UI during a match (game.js:54, ui.js:471) | Copied value | Copied by `Normalized()` (EuchreGame.cs:23) | needs a decision (goes with D7) |
| D13 | Player name default | "MyPlayerName", cut to 16 characters (ui.js:254, 382) | Engine "You" (21); app "Player", no limit here (AppSettings:16, 84) | Engine "You" (EuchreState.cs:28); app "Player" (Settings.cs:29, 71) | intentional platform difference |
| D14 | Computer names | Three drawn at random from 24 (ui.js:32-43, 383) | Engine lists the 24 (28-32), but the app always takes the first three of a list of 8: Ruth, Marta, Dale (AppSettings:80-90). Engine default order is Ruth, Dale, Marta (21) | Same as iOS (EuchreState.cs:28, 37-42; Settings.cs:66-76) | needs a decision |
| D15 | Legal plays out of turn | `legalPlays` ignores phase and turn and returns cards anyway (game.js:436-443) | Empty unless it is that seat's turn to play (410-414) | Same as Swift (EuchreGame.cs:129-134) | needs a decision (recommend Swift's) |
| D16 | `illegalReason` for a playable card | Gives a false "you must follow…" once a trick has started, so callers must check `isLegal` first (game.js:449-468) | nil (436, 442) | null (EuchreGame.cs:162, 167) | bug (JavaScript, latent): current callers check first |
| D17 | Follow-suit refusal, three or more cards | "A and B and C" (game.js:466) | "A, B and C" (444, Card.swift:143) | "A, B and C" (EuchreGame.cs:169, Card.cs:173) | needs a decision (recommend Swift's) |
| D18 | Discarding a card not held | "that card could not be discarded" (game.js:1008-1009) | "that card is not in your hand" (381) | Same as Swift (97) | needs a decision (recommend Swift's) |
| D19 | Malformed input | "no game in progress", "malformed action", "unknown action", "not a seat at this table", "no card given", "that is not a card", "that is not a suit" (game.js:452, 964-970, 984-986, 1007, 1015) | Types rule most out; only the seat message exists (338) | Seat and "that is not a suit" (54, 81); "that is not something you can do in euchre" (108) | intentional platform difference; a shared engine should keep the JavaScript checks |
| D20 | Internal faults | Any exception becomes `{ok: false, fatal: true, error}` (game.js:1035-1057). Wrong hand size at the discard is an ordinary refusal (422) | `.faulted(reason)` at named places (575, 671, 699, 736). Traps elsewhere are not caught | `Faulted` at the same places (313, 414, 444, 489); exceptions are not caught | intentional platform difference |
| D21 | Result of an action | `{ok, reason, fatal, error}` | `ok, reason, fault` (Events.swift:63-71) | `IsOk, Reason, IsFault` (Events.cs:49-54) | intentional platform difference |
| D22 | Action names and shape | `{type: 'order', alone}`, `{type: 'call', suit: 'H', alone}`, `{type: 'discard', card: 'QS'}` (game.js:958-961) | `.orderUp(alone:)`, `.callSuit(_, alone:)`, plus `.newGame` (272-288); not Codable | JSON `orderUp`, `callSuit`, `newGame`, with members `Alone`, `Suit`, `Card` and suits written as "Hearts" (EuchreState.cs:205-230, Card.cs:11) | needs a decision. C# JSON would be refused by the online server |
| D23 | State shape | -1 for no dealer, maker, sitting out or winner (game.js:66-80). `gameOver` stored | Optionals; `gameOver` computed (202-214, 267) | Nullables; `IsGameOver` computed (EuchreState.cs:162-174, 196) | intentional platform difference |
| D24 | Bid log | `{player, action, suit, alone}`; `action` is "pass" or the spoken words. Only passes have a `round` (game.js:323, 382) | `kind`, `round` and `words` on every bid (98-116) | Same as Swift (EuchreState.cs:93) | needs a decision |
| D25 | Hand result | A thrown-in hand has only `thrownIn`, `deltas`, `label` (game.js:407). Others add `scoringSide` (601). `gameOver` only when won (611) | Every field always present, with a summary for thrown-in hands (724-726) | Same as Swift (471-478) | needs a decision |
| D26 | Seat status | `human`, `bot` or `away` (game.js:42-48) | `human` or `bot` (Events.swift:75-77) | `Human` or `Bot` (Events.cs:61) | intentional platform difference; online play needs `away` |
| D27 | Card in saved or sent data | Object `{r, s, id}`; actions carry "QS" (cards.js:62, view.js:70) | Codable default, rank number plus suit letter (Card.swift:100-102); the state is not Codable | The string "QS" (Card.cs:150-166) | needs a decision |
| D28 | Hidden information view | `SH.View.forSeat` projects one seat's view (view.js:88-195) | None; the app must not show other hands (ENGINES.md) | None | needs a decision. Online play on Windows or iOS would need it |
| D29 | Event ids | Start at 0; taken out of what a seat receives (game.js:124, 155-167) | Start at 1; kept (Events.swift:39, 52) | Start at 1; kept (Events.cs:26, 37) | needs a decision |
| D30 | Event kinds | deal, hand, bid, info, play, trick, result, error. `hand` is the private message | `you` for private, `hand` for a hand's result, `game` for a game's result (591, 871, 879) | Same as Swift (328, 640, 649) | needs a decision |
| D31 | Event data | `player` and `card` on plays, `winner` on tricks (game.js:492, 516) | `seat` and `cards` on most events (584, 765, 786) | Same as Swift (321, 518, 541) | needs a decision |
| D32 | Short announcements | Most public events and the deal have `textPlain`, used when "Fuller announcements" is off; that setting also shortens Trick (ui.js:531, 1279, 1395) | None | None | needs a decision |
| D33 | Opening message | Added by the browser to its log, not by the engine; not spoken (ui.js:427-429) | Engine event to each seat as the game is created (320-330). Same words | Same as Swift (32-44) | needs a decision |
| D34 | New game message | None | "A new game, to N points. Games won: …" (626) | Engine has it (366), but the app shows "New game." and the opening message again (GameSession.cs:195-198) | needs a decision |
| D35 | Game won message ending | "Deal to start another." (game.js:616) | "Start a new game to play another." (882) | Same as Swift (652) | needs a decision (goes with D5) |
| D36 | Failed accounting check | Event kind `error` (game.js:668) | Kind `.info` (911), though `.error` exists | Kind `Info` (685) | needs a decision (recommend `error`) |
| D37 | Your own discard spoken | Said twice offline: the UI says "You put back the…" and so does the engine's private event (ui.js:2560, game.js:429) | Once | Once | **likely bug (browser UI)**, from reading; not run |
| D38 | Status: before the deal and after a game | Empty before the deal. After a game, only "Hand N complete. Score X to Y." (ui.js:1690-1695) | "No hand has been dealt yet."; "Game over — … win, X to Y." (427, 445-448) | Same as Swift (466, 486-490) | needs a decision (recommend Swift's) |
| D39 | Turn prompt | Adds "Press H to hear…" when bidding, "then activate the Put back button", "Press N or Enter on…" (ui.js:1238-1258) | No key names; "Choose Deal next hand." (458-475) | Same as Swift (505-523) | intentional platform difference |
| D40 | Who is here | "You are playing on your own against the computer."; waiting time after 3 seconds; table code and connection online; "away" (ui.js:1619-1652) | "You are playing against the computer."; "The game is over." (356, 369) | Same as Swift (385, 399) | needs a decision on the wording; online parts are intentional |
| D41 | End-of-hand reveal | One sentence, then visual rows of cards (ui.js:2106-2131) | One string that also lists the upcard, the discard and the kitty (413-416). Spoken, not added to the log (Session:472-476) | Same string (450-453), and added to the log (Session:401-407) | needs a decision (log or not) |
| D42 | Cards played before any deal | Reads the name of a missing upcard, which would throw (ui.js:1512-1516). Not known to be reachable | "No hand has been dealt yet, so there is nothing to count." (241) | Same as Swift (260) | bug (JavaScript, latent) |
| D43 | Why a card is not playable | In the UI. Says "the hand is over" after a game; "not playable right now" before a deal (ui.js:2085-2102) | `whyNot` in the engine: "the game is over", "no hand has been dealt yet" (450-474) | `WhyNot`, same as Swift (177-203) | needs a decision (recommend Swift's) |
| D44 | Written transcript | `transcript()` for export and bug reports (game.js:788-896) | None | None | needs a decision |
| D45 | AI entry point | `decide(state, seat)` does not check whose turn it is; `act` applies the move and throws if it is refused (ai.js:430-460) | `decide` returns nil unless that seat is to act (361-362); no `act` | Same as Swift, and null for an empty hand (415, 423) | needs a decision (recommend Swift's guard) |
| D46 | Order the dealer's six cards are shown | The card taken comes first while choosing a discard (ui.js:2247-2258) | Sorted in with the rest (Session:90) | Sorted in with the rest (Session:104) | needs a decision |

## One bug all three share

**Cards played counts the current trick twice.** A card goes into `played` the moment it is played, and the Cards played review then adds the current trick again.

- JavaScript: game.js:486-487 and ui.js:1518
- Swift: EuchreGame.swift:761-762 and EuchreReview.swift:245
- C#: EuchreGame.cs:514-515 and EuchreReview.cs:263

It is right between tricks and wrong during one. In the C# run, 10,764 of the 356,364 reads said more than 7 of the 7 trump had been played. Other reads during a trick are too high without looking impossible. The computer players are not affected, because they use a set of cards.

A smaller shared point: when a player's name is "You", review text says "You is winning with…" and "You is dealing". Events handle "You" correctly; the review text does not. No app uses "You" as its default name.

## Confirmed identical

Run for JavaScript and C#, and read in Swift:

- Card ids: rank then suit, ten is "T" ("TD", "9C"). Names and short text.
- Bowers, the suit the left bower counts as, card strength, which card wins, and hand sorting.
- The deal: three-two then two-three from the dealer's left, then the upcard, then three in the kitty. The first dealer is random, then the deal rotates, across games too.
- Order of random draws: first dealer, then 23 for the shuffle, one for each bid, one for each play on Easy and Normal, and one more when that play is random. None for plays on Hard, or for discards.
- Turn order, the two bidding rounds, the turned-down suit, stick the dealer, and throwing a hand in.
- Going alone: the partner is skipped, and a dealer who is sitting out still picks up and discards.
- Follow-suit rules, and the order refusals are checked in.
- Scoring (1, 2, 4 for a lone march, 2 for a euchre), the win test, and the accounting check.
- Every AI number: card values, void and length bonuses, thresholds 2.00 and 2.20, the upcard weights, the 0.18 bonus for the same color suit, going alone at 3.10, bid noise, and random plays at 30% on Easy and 10% on Normal.
- Rule defaults: 10 points, stick the dealer off, going alone on, Normal. Targets offered are 5, 10, 11 and 15. Default pace is Relaxed.
- All event sentences except D33 to D35.
- Review text for Hand, Trick (fuller form), Last trick, Trump and partner, Cards played, Play order and the hand's result; Scores except for D6; Status except for D38.
- The Swift and C# engines and review text: no difference in rules, decisions or wording was found by reading.
- The help text is the same in Swift and C#. The browser has the same content as HTML.

## What the JavaScript engine needs from its host

Checked by loading `cards.js`, `game.js`, `ai.js` and `view.js` into a bare context with no `window`, `document` or timers, and playing a full game to the end, with the state put through JSON every few moves.

- **Globals:** each file attaches to one global, `SH`, on `window` if there is one and otherwise `globalThis` (game.js:1102, cards.js:204, ai.js:473, view.js:202). The host needs `globalThis`. They are plain scripts, not modules.
- **Load order matters:** cards, game, ai. `game.js` and `ai.js` read `SH.Cards` and `SH.Game` as they load (game.js:22, ai.js:26). `view.js` can load at any point.
- **Math.random:** nine places in the source. First dealer (game.js:246), bid noise (ai.js:118, 119 and 120, one used per bid), random plays (ai.js:404, 405, 407, 408), plus the shuffle's default (cards.js:138).
- **Timers, dates, storage, network, DOM, console:** none in these four files. Pace is in `ui.js` and the shared transport files.
- **Language level:** ES5 syntax, plus `JSON`. It relies on `Array.sort` being stable for AI ties, which ES2019 and later guarantee.
- **State is plain JSON:** cards are compared by id, not identity, so saving and loading is safe.
- **Growth:** `events` and `history` are never trimmed, so they grow for the length of a match.
- **config.js** only sets a name and a server address, for the transport. The engine does not use it.
- **ui.js** needs the DOM, `localStorage`, timers and `SH.Table`. All the JavaScript review text is in there, so a shared engine has to move it out first.
