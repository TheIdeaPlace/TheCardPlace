# Spades: JavaScript, Swift and C# compared

Commits read: TheWorkBench `b70efa9`, TheCardPlace `0ba2d71`. No repo was changed.

File shorthand:
- JS: `game.js`, `ai.js`, `cards.js`, `view.js`, `ui.js` are in `TheWorkBench\thecardplace\spades\js\`. `room.js`, `localserver.js`, `table.js` are in `TheWorkBench\thecardplace\shared\js\`.
- Swift: `SpadesGame.swift`, `SpadesAI.swift`, `SpadesCards.swift`, `SpadesReview.swift` are in `ios\CardGamesKit\Sources\SpadesEngine\`. `Card.swift`, `Events.swift`, `Random.swift` are in `Sources\CardCore\`. `SpadesSession.swift`, `SpadesTableView.swift` are in `ios\TheCardPlace\Games\Spades\`. `AppSettings.swift` is in `ios\TheCardPlace\Shared\`.
- C#: `SpadesGame.cs`, `SpadesState.cs`, `SpadesAI.cs`, `SpadesReview.cs` are in `src\TheCardPlace.Spades\`. `Card.cs`, `Events.cs`, `RandomSource.cs`, `Engine.cs` are in `src\TheCardPlace.Core\`. `SpadesSession.cs`, `GameSession.cs`, `GameKind.cs`, `SpokenText.cs`, `Announcer.cs`, `Settings.cs` are in `src\TheCardPlace.Play\`.

## How this was checked

- All three engines were read side by side.
- **JS against C# was also run.** The real JS files and a copy of the C# sources were given the same shuffles and first dealer, and every event sentence, legal card, legal bid, refusal reason, review sentence, score and bag count was compared after every action. That covered 400 complete games with the computer players, over four rule sets, and 150 games of random legal play (85 reached game over, the rest stopped at 60 further hands). The only differences were the review wording in rows 23 to 25. Four constructed endings (level above the target, both above, one above, neither) also matched.
- **Swift was read, not run:** there is no Swift compiler on this PC. Every statement about Swift below comes from its source.
- App-level behavior (buttons, speech, focus) was read, not run.

## Settled since

Spades on every platform now runs the JavaScript rules, so the rows about the engines no longer
apply. What was decided for the ones a player could notice:

- **Rows 18, 23, 24, 25 and 26:** the Windows wording is used everywhere, and the rules keep the
  cards played this hand.
- **Rows 5, 7, 35 and 38:** fixed.
- **Rows 1, 30, 31, 32 and 36:** not changed. Each platform keeps its own target scores, tables and
  pause before a computer bids.

## Differences

| # | Area | JavaScript | Swift | C# | Kind |
|---|---|---|---|---|---|
| 1 | Target score choices | 250 or 500 (`spades\index.html:381-382`); default 500 (`ui.js:66`) | 250 or 500 (`SpadesTableView.swift:72-73`); default 500 | **200, 300 or 500** (`GameKind.cs:72`); default 500. The comments at `SpadesState.cs:7` and `GameKind.cs:54` say it matches the web; it doesn't | Needs a decision (likely bug). Changes when a game ends |
| 2 | Random generator | Caller's `rng()` returning a float, else `Math.random` (`cards.js:130`, `game.js:243`). The room and local server pass none (`room.js:730`, `localserver.js:194`), so real games can't be seeded | SplitMix64 when seeded, system generator otherwise (`Random.swift:26-36`) | The same SplitMix64 (`RandomSource.cs:24-40`); unseeded uses `Random.Shared` | Needs a decision |
| 3 | Turning a random number into an index | `floor(rng() * n)` (`cards.js:132`, `game.js:243`) | `next() % n` (`Random.swift:46`) | `Next() % n` (`RandomSource.cs:49`) | Needs a decision. The same seed deals different hands in JS than in the other two. Draw count and order are the same |
| 4 | Generator that returns exactly 1 | The first-dealer draw is protected (`game.js:243`), the shuffle isn't (`cards.js:132`). Run with a generator returning 1, the deck becomes 53 entries with an undefined card. `Math.random` never returns 1, so only injected generators are affected | Can't happen | Can't happen | Bug (latent, JS) |
| 5 | Internal fault flag | Returns `fault: true` (`game.js:668`), but the room and local server test `r.fatal` (`room.js:732`, `localserver.js:195`), so a faulted game is treated as an ordinary refusal and carries on with damaged state | `ActionResult.fault` (`Events.swift:66-70`) | `ActionResult.IsFault` (`Events.cs:49-53`) | **Bug (JS)**. Hearts has the same flag name; euchre, cribbage and sheephead use `fatal` |
| 6 | What raises a fault | Only a caught exception (`game.js:661`) | Explicit checks: table shape (`SpadesGame.swift:597`), trick of four (`:448`), all bids in and 13 tricks taken (`:529`) | The same explicit checks (`SpadesGame.cs:501`, `:331`, `:419`) | Needs a decision (keep the checks) |
| 7 | `vb()` helper as the room uses it | Returns the seat's name and ignores other arguments (`game.js:183`). The room calls it for a verb (`room.js:414-416`), so a timed-out player is logged as "AnnAnn stopped responding." (the sentence was reproduced by running that expression) | Name only; no room | Name only; no room | **Bug (JS online)**. Hearts' `vb` has the same shape |
| 8 | Actions | `start`, `bid`, `play`, `nextHand` (`game.js:626-630`). A new game is a new server (`ui.js:1578-1609`) | Adds `newGame`, which keeps names and rules, is refused in idle with "the game has not started", and logs "A new game is ready." (`SpadesGame.swift:621-625`) | Adds `NewGame` with the same behavior (`SpadesGame.cs:524-528`), but the app builds a new state instead and logs "New game." (`GameSession.cs:189-200`) | Needs a decision |
| 9 | Refusals for malformed input | "no game in progress", "malformed action", "unknown action", checked before the seat (`game.js:633-639`) | Not expressible; the seat is checked first (`SpadesGame.swift:600`) | Seat first, then "that is not a move in spades" for null or unknown (`SpadesGame.cs:503`, `:532`) | Platform difference. A JSON boundary needs the JS checks |
| 10 | `whyNot` | Takes a card id and assumes the seat holds it. No check of seat, phase, turn or possession; never says "legal" (`game.js:422-433`) | Checks all of those and returns nil when the card is legal (`SpadesGame.swift:389-396`) | Same as Swift (`SpadesGame.cs:261-269`) | Needs a decision (use the fuller one). Reasons given by `applyAction` are identical |
| 11 | Missing or empty names | Kept as given: empty or undefined (`game.js:98`). `createGame()` with no config throws, despite `config \|\| {}` at `:120` | Falls back to You, East, South, West (`SpadesGame.swift:232-233`) | Same fallback (`SpadesGame.cs:82-83`) | Needs a decision |
| 12 | Names at a real table | Player, East, South, West (`ui.js:1601`); typed name or "MyPlayerName" (`:1579`); online "Seat 1" to "Seat 4" (`:1389`) | Player, then Ruth, Marta, Dale (`AppSettings.swift:80-90`). The comment there says the browser games use the same list; spades doesn't | Same as Swift (`Settings.cs:66-80`) | Needs a decision |
| 13 | Rule number types | Any finite number, fractions included; text such as `"250"` falls back to the default (`game.js:148-154`) | `Int` only (`SpadesGame.swift:31-37`) | `int` only (`SpadesState.cs:24-34`) | Needs a decision (validate at the boundary). Valid whole numbers behave the same |
| 14 | Config ownership | Keeps the caller's object (`game.js:120`) | A value copy | An explicit copy (`SpadesGame.cs:68`) | Platform difference |
| 15 | Difficulty value | Text, always `'hard'` (`ui.js:1394`, `:1606`) | easy, normal, hard; default normal (`SpadesGame.swift:42`) | The same, default Normal (`SpadesState.cs:22`) | No effect on play: no AI reads it |
| 16 | "Nobody" values | `-1` for no dealer, no winner and nobody to act (`game.js:122`, `:139`, `:617`) | `nil` (`SpadesGame.swift:151`, `:173`, `:586`) | `null` (`SpadesState.cs:137`, `:162`; `SpadesGame.cs:486`) | Platform difference; the adapter must convert |
| 17 | Seat occupants | `human`, `bot`, `away` (`game.js:103-104`; `room.js:409`). A computer plays an away seat | `human`, `bot` (`Events.swift:75`) | `Human`, `Bot` (`Events.cs:61`) | Platform difference (online play). The shared engine needs `away` |
| 18 | Cards played this hand | Not kept; only the current and last trick | `playedThisHand` (`SpadesGame.swift:165`, `:430`) | `PlayedThisHand` (`SpadesState.cs:153`; `SpadesGame.cs:308`) | Needs a decision. Row 25 depends on it. `view.js:155-158` must rule on any new state key |
| 19 | State, card and action JSON | camelCase; card `{id, r, s}`; `{type:'bid', bid:3}`, `{type:'play', card:'QS'}` (`cards.js:64`, `game.js:652-655`) | State and actions aren't Codable (`SpadesGame.swift:143`, `:176`); a Card is Codable from its rank and suit, not its id (`Card.swift:100-102`) | PascalCase; a card is `"QS"`; `{"type":"bid","Tricks":3}`, `{"type":"play","Card":"QS"}` (`SpadesState.cs:169-183`, `Card.cs:150`; printed by running it) | Needs a decision. The wire formats are incompatible |
| 20 | Hiding other hands | `View.forSeat` sends a per-seat allowlist (`view.js:96-148`) | None; the app doesn't draw them | None | Platform difference; needed for online play |
| 21 | Event kinds | `nil` for all nil news (`game.js:458`, `:557`) and `bags` for the penalty (`:563`) | `.bid` and `.score` (`SpadesGame.swift:462`, `:545`, `:549`) | `Bid` and `Score` (`SpadesGame.cs:344`, `:435`, `:440`) | Needs a decision. The web interrupts speech for these (`ui.js:1018`). On Windows another seat's nil news falls in the Moves category (`Announcer.cs:76-77`), which is filtered by settings |
| 22 | Event fields | Deal has no seat (`game.js:257`); bid carries `bid` (`:298`); play carries a card id (`:411`); trick has no card (`:451`); score carries `team` and `delta` (`:554`); bags carries `team` (`:564`) | Deal has the dealer's seat (`SpadesGame.swift:305`); play and trick carry `cards` (`:432`, `:457`); no bid, team or delta | Same as Swift (`SpadesGame.cs:166`, `:310`, `:339`) | Needs a decision (send the union) |
| 23 | Suit-led wording in trick and status | "Clubs was led." (`ui.js:278`, `:417`) | "Clubs was led." (`SpadesReview.swift:48`, `:183`) | "Clubs were led." (`SpadesReview.cs:63`, `:216`) | Needs a decision. C# notes the change at `:62` |
| 24 | Contract review (B) | No nil information (`ui.js:306-329`). Before the first deal it says "Ann and South bid 0, took 0 — made it exactly." for both sides | Adds "East bid nil and has not taken a trick." or "has taken 2 tricks." (`SpadesReview.swift:94-102`). "Nobody has bid yet." when idle (`:79`) | Same as Swift (`SpadesReview.cs:97`, `:113-121`) | Needs a decision; the idle sentence is a small JS bug |
| 25 | Cards played review (C) | "3 tricks played, 10 to go. Spades are broken." (`ui.js:347-353`) | Adds how many spades have gone and "Highest still out: ..." (`SpadesReview.swift:116-130`) | Same as Swift (`SpadesReview.cs:138-155`) | Needs a decision |
| 26 | Status before the first deal | Empty (`ui.js:431`) | "Ready to start." (`SpadesReview.swift:165`) | "Ready to start." (`SpadesReview.cs:196`) | Needs a decision (minor) |
| 27 | Text after the engine | Spoken as written | Refusals get a capital and a full stop (`SpadesSession.swift:285`) | The same for refusals (`GameSession.cs:245`), and all speech and log lines have dashes, semicolons, colons and brackets replaced (`SpokenText.cs:18-37`; `GameSession.cs:125`; `Announcer.cs:128`, `:156`) | Platform difference. Engine text is the same; the Windows log isn't letter for letter |
| 28 | Refused card | Only the reason: "you must follow hearts" (`ui.js:1752-1754`). The card's label also carries it (`:648-651`) | "Ace of Clubs cannot be played: you must follow hearts." (`SpadesSession.swift:224`) | The same sentence (`SpadesSession.cs:196`), then row 27's changes | Needs a decision |
| 29 | Choosing a card while bidding | "Bidding first. Choose how many tricks you will take." (`ui.js:947`) | "Bid first." (`SpadesSession.swift:217`) | "Bid first. The bid amount and Bid nil are in the controls.", or "Bidding. Waiting for East." (`SpadesSession.cs:186`) | Needs a decision (minor) |
| 30 | Word for a seat that hasn't bid, in tables | "still to bid" (`ui.js:244`, `:825`) | "not yet" (`SpadesSession.swift:206`) | "not yet" (`SpadesSession.cs:66`) | Needs a decision (minor). The engine review text says "still to bid" in all three |
| 31 | Bags warning | Names the limit and warns "one more costs 100" one bag short (`ui.js:843-847`) | Number only (`SpadesSession.swift:137`) | Number only (`SpadesSession.cs:120`) | Needs a decision |
| 32 | Hands-played table | Bid, took and score change (`ui.js:873-878`) | Dealer, score change, running score, bags (`SpadesSession.swift:149-155`) | Same as Swift (`SpadesSession.cs:124-129`) | Needs a decision. The stored history record is the same in all three |
| 33 | Opening bid choice | Nothing chosen; nil is in the same list (`ui.js:504-514`) | Starts at 3; nil is a separate button (`SpadesSession.swift:44`, `:185`) | Starts at 3; nil is a separate button (`SpadesSession.cs:11`, `:163`) | Platform difference |
| 34 | N key during your bid | Places the chosen bid, because the bid button is marked as the advance button (`ui.js:443`, `:534`, `:1185-1190`), except inside the bid list | The bid button has no key (`SpadesSession.swift:171`) | Never bids; reads the status (`GameSession.cs:83-98`) | Needs a decision |
| 35 | "Wait for me to continue" pace | Offered (`index.html:396`), but turned into a delay of 0 (`ui.js:1588`, its only use in play), so computer plays run immediately | Waits for Continue (`SpadesSession.swift:327`) | Waits for Continue (`GameSession.cs:318`) | **Bug (JS)**. Hearts has the same line (`hearts\js\ui.js:1476`) |
| 36 | Pause before computer bids | Same delay as plays (`localserver.js:156-172`); online always 1.2 seconds (`worker\src\index.js:172`) | No pause before bids (`SpadesSession.swift:326`) | No pause before bids (`SpadesEngine.cs:33`) | Needs a decision |
| 37 | AI asked about a seat that isn't on turn | `decide` still returns a bid during bidding (`ai.js:372-375`) | nil (`SpadesAI.swift:29`) | null (`SpadesAI.cs:34`) | Platform difference (API). `ai.js:383` `act` only asks for the right seat |
| 38 | Hint when leading | Says "Spades have not been broken, so they cannot be led yet." even when the hand is all spades and they can be led (`ui.js:696`) | No such hint | No such hint | Bug (JS, minor) |

### Found in passing, outside the engine

- `ui.js:965-968`: `act` reports success whenever `Table.act` returns any object, including its refusals "not connected" and "still waiting for the last move" (`table.js:160`, `:167`). Those two don't go through the rejection handler, so nothing is said. Read, not run.

## Confirmed identical

Swift by reading; JS and C# by reading and by the runs above.

- **Turn order and dealing:** the first dealer is drawn at random after the shuffle, from the same generator; the deal then passes left. Left of the dealer bids first and leads first; the trick winner leads next. Seats 0 and 2 play 1 and 3.
- **Deck and hands:** starting deck order (clubs, diamonds, hearts, spades, ace down to two), Fisher-Yates from the end, 13 consecutive cards per seat, and hand sort order. A shuffle uses 51 draws, plus 1 for the first dealer of a game. Nothing else uses randomness, the AI included.
- **Bidding:** 0 to 13, 0 is nil, once around, no blind nil, no minimum for the partnership.
- **Legal plays and refusal reasons** returned by `applyAction`, for valid actions.
- **Breaking spades:** any spade played breaks them, including one led from an all-spade hand.
- **Trick winner.**
- **Scoring:** 10 per trick bid, or minus the whole contract; 1 point and 1 bag per overtrick, on a made contract only; 100 off per 10 bags, repeated if needed, with the remainder carried over; nil plus or minus 100; a failed nil's tricks count toward the contract; double nil counts as a made contract of zero, so its tricks become bags. A bag penalty of 0 is allowed; other rules at 0 or below use the default.
- **Game end:** first to the target, higher score wins if both pass it, level and both past it plays another hand. No losing score limit.
- **AI:** hand strength, nil test, bid adjustments, lead, follow, nil and cover play, tie-breaking, and remembering only the current and last trick. One level of play.
- **Defaults:** 500 points, 10 bags, 100 penalty, 100 nil, Brisk pace (900 ms).
- **Card ids and names:** "QS", "TD"; "Queen of Spades"; ", trump" added to spades in `describe`; short text with "10" for the ten.
- **Event sentences and their order,** for every action all three share.
- **Review sentences:** hand, last trick, scores, play order, who is here, and status apart from rows 23 and 26.
- **Help text:** Swift and C# match exactly. The web version adds list and key instructions.
- **When `nextHand` is accepted:** hand over only. `start` and `nextHand` are accepted from any seat.

## What the JS engine depends on

`cards.js`, `game.js`, `ai.js` and `view.js`:

- **Global:** each file is a plain script, not a module. It attaches to `window` if that exists, otherwise `globalThis` (`cards.js:196`, `game.js:703`, `ai.js:407`, `view.js:160`), under `SH`. Every game uses the same `SH.Cards`, `SH.Game`, `SH.AI` and `SH.View` names, so **two games can't be loaded in one runtime** without separate contexts or a wrapper.
- **Load order:** `cards.js`, `game.js`, `ai.js`. `game.js:75` and `ai.js:43-44` read their dependencies once, at load. `view.js` needs neither.
- **Randomness:** `Math.random`, only when no `rng` is passed (`cards.js:130`, `game.js:243`). `AI.act` calls `applyAction` without one (`ai.js:388`), which is harmless because bids and plays draw nothing.
- **Nothing else:** no DOM, timers, dates, storage, network, console, `crypto`, promises, `import` or `require`. The syntax is ES5, so an embedded engine such as JavaScriptCore should be able to run it. That wasn't tried.
- **State is plain data** with no functions or cycles. Cards are compared by id and fields, so a state that has been through JSON still works.
- **Review text isn't in the engine.** It's in `ui.js:223-432`, using the page-level `state` and `mySeat`. To share it, it has to move into a file of its own. For this audit those functions were lifted out and run unchanged with only `SH.Cards` and `SH.Game`, so they need no browser.
- `config.js` sets only the game name and online address. Timers are in `localserver.js`, `table.js` and `ui.js`.
