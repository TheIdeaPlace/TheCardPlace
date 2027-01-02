# Sheephead: JavaScript, Swift and C# compared

Read-only audit. TheWorkBench at b70efa9, TheCardPlace at 0ba2d71.

File keys used below:
- JS `game.js`, `ai.js`, `cards.js`, `view.js`, `ui.js`: `TheWorkBench/thecardplace/sheephead-multiplayer/js/`. `table.js`, `room.js`: `thecardplace/shared/js/`.
- Swift `Game`, `AI`, `Cards`, `Review`: `ios/CardGamesKit/Sources/SheepheadEngine/Sheephead*.swift`. `Card`, `Events`, `Random`: `Sources/CardCore/`. `Session`: `ios/TheCardPlace/Games/Sheephead/SheepheadSession.swift`.
- C# `Game`, `AI`, `Cards`, `Review`, `State`, `Engine`: `TheCardPlace/src/TheCardPlace.Sheephead/Sheephead*.cs`. `Core/…`: `src/TheCardPlace.Core/`. `Play/…`: `src/TheCardPlace.Play/`.

## How this was checked

- **JS against C#: run.** The same seeded generator, deck order and integer draw were put under both, and the JS AI's own choice was compared with C#'s at every step: 576 games, 2,304 hands, about 82,000 steps, at 3 to 6 players, all three difficulties, both all-pass rules and mixed doublers. 582 hands were leasters and 605 deals were redeals (most forced, by making everyone pass). Compared after every step: action, phase, turn, every hand, every score, every event sentence, and 11 review sentences for every seat.
- The review sentences before the first deal were left out of the run and compared by reading (D35). Refusals were compared by reading, with a few run in JS.
- **Result:** no difference in any AI decision, hand, turn or score. The only text differences are D1, D2, D3, D5 and D9.
- **Swift: read only.** There is no Swift toolchain on this PC. Every Swift engine file was read beside the C#. "Swift = C#" means by reading, not by running.
- The harness is in `sheephead-harness/` beside this file (`cs/Main.cs` writes the dump, `cmp.js` and `cmp2.js` replay it in JS).

**Origin:** the native versions come from the current game (`sheephead-multiplayer`), not the retired `sheephead/js`. The retired game says "your team" or "the other team" in the summary, appends the picker's private sentence to the public one, and has no seat argument on `doBury`. Swift and C# say "the defenders", use addressed private events and check the seat, as the current game does. C# was ported from Swift. The AI and card files of the two JS games are identical apart from that `doBury` argument and the global wrapper.

## Settled since

Sheephead on every platform now runs the JavaScript rules, so the rows about the engines no longer
apply. What was decided for the ones a player could notice:

- **D1, D2, D3 and D4:** fixed everywhere.
- **D5 to D10, D19 and D35:** the Windows wording is used everywhere, and the lines about the blind
  and the bury are in the log on every platform. Reasons are part of a sentence, and each platform
  makes a whole one of them.
- **D12:** the deal and the private lines have kinds of their own.
- **D14 and D15:** a fault stops the table and says so. A hand that doesn't add up is written in the
  log.
- **D36:** the prompts are the Windows ones. The web page adds its own key names, and no longer says
  "activate the Bury button".
- **D23, D24, D37, D38, D39 and D41:** not changed.
- **A player named "You":** the review sentences use the right verb, as the web's event lines did. The
  apps said "You is the picker".

## Differences

| # | Area | JavaScript | Swift | C# | Kind |
|---|---|---|---|---|---|
| D1 | Picker review (P), seat holding the jack of diamonds | Says "the partner is still unknown — and the picker may be holding it". It tests `state.partner === mySeat` (ui.js:1440), but the view omits `partner` until the sides are public (view.js:198), and offline play uses the same view (table.js:114). The "secret partner" sentence can never be reached | Tests the seat's own hand, says "You hold the Jack of Diamonds, so you are the secret partner" (Review:148) | Same as Swift (Review:159) | **Bug in JS** |
| D2 | Play order review (O) and role tags for the secret partner's own seat | No "partner" tag on your own seat until the jack is played; same cause (ui.js:1754) | Tagged "partner" for yourself after the bury (Review:182) | Same as Swift (Review:202) | **Bug in JS** |
| D3 | Cards played review (C) at four players | "Trump played: N of 14", fixed number (ui.js:1454), though only 12 trump are in the deck | "of 12" (Review:161) | "of 12" (Review:173) | **Bug in JS** |
| D4 | Picker review during the bury, picker holds the jack | "Somebody else holds the Jack of Diamonds and is your secret partner", which is false: `alone` is not set until after the bury (ui.js:1435, game.js:347) | Same false sentence (Review:143) | Same; a comment calls it a known bug (Review:150) | **Bug in all three** (not a difference; listed so it is fixed once). Hit 420 times in the runs |
| D5 | Hand summary with three doublers | "A and B and the redeal" (game.js:450) | "A, B and the redeal" (Game:633, Events:138) | Same as Swift (Game:477) | Needs a decision (wording) |
| D6 | Follow-suit refusal | "You must follow Clubs." (game.js:474) | "You must follow clubs." (Game:341) | "You must follow clubs." (Game:108) | Needs a decision (wording) |
| D7 | Refusal for a card not in your hand | When following: "You must follow Clubs." When leading: "that card cannot be played" (game.js:1121) | "You do not hold the …" (Game:401) | Same as Swift (Game:185) | Needs a decision; JS reason is misleading |
| D8 | Other refusal reasons | Fragments: "not your turn", "not the picking phase", "nothing to bury", "only the picker buries", "no cards given", "those cards could not be buried", "not the playing phase", "the hand is not over", "the game has already started", "not a seat at this table" (game.js:1057-1125). ui.js:168 adds a period, so online a follow refusal is "Clubs.." | Full sentences; separate reasons for wrong count, card named twice and card not held (Game:365-413) | Same as Swift, plus "That is not something you can do in this game." for an unknown action (Game:141-203) | Needs a decision (wording); double period is a small JS bug |
| D9 | Private event naming the blind after a pick | None. The cards are only in the hand review and labels | "From the blind: …" to the picker (Game:493) | Same (Game:323) | Needs a decision |
| D10 | "You buried N points." | Spoken by the interface, before "… buries 2 cards", and never logged (ui.js:2348) | Private engine event after the bury line, so logged (Game:536) | Same as Swift (Game:374) | Needs a decision |
| D11 | Terse play sentence | Play events carry `textPlain` without trump and points, for the "Include point values" option (game.js:499, 513; ui.js:545) | Full sentence only (Game:643) | Full sentence only (Game:488) | Needs a decision (JS feature missing natively) |
| D12 | Event kinds | info, pick, pass, bury, play, trick, score, error. Deal and private lines are `info` (game.js:142, 264, 345, 394) | deal, pick (also passes and buries), you (private), info, play, trick, score (Game:479-704) | Same as Swift (Game:307-549) | Needs a decision |
| D13 | Event fields and ids | Ids from 0; `player`, `card`, `winner`, `points`, `audience`. `eventsFor` strips `id` and `audience` (game.js:171-232) | Ids from 1; `seat`, `cards`, `audience`, all kept (Events:7-54) | Same as Swift (Core/Events.cs:16-38) | Needs a decision. Ids expose gaps left by private events, which matters once native seats are online |
| D14 | Accounting failure at hand end | Action succeeds and an `error` event is logged, asking for an exported log (game.js:567) | `.faulted`, no event (Game:708). The iOS session then returns before reading out new events, so the result is not spoken (Session:361, 410) | `Faulted`, no event (Game:553); the bot loop stops (Play/GameSession.cs, `DriveBots`) | Needs a decision. Never happened in the runs |
| D15 | Exception inside the engine | Caught; returns `fatal: true` (game.js:1127) | No catch; a trap ends the app | No catch in `ApplyAction` (Game:139); `DriveBots` catches | Platform difference; settle it for a shared engine |
| D16 | Actions | start, pick, pass, bury, play, nextHand (game.js:1015). `newGame` is "unknown action" | Adds `newGame` (Game:410) | Adds `newGame` (Game:195) | Needs a decision |
| D17 | Action wire shape | `{type:"bury", cards:["7C","8C"]}`, `{type:"play", card:"QC"}` (game.js:1082, 1120) | Enum, not Codable (Game:233) | `type` names match, but properties serialize as `Cards` and `Card` (State:203-234, Core/Engine.cs:53: no naming policy) | Needs a decision. C# JSON is not accepted by the JS gate as is |
| D18 | `legalPlays` | No turn or phase check: returns cards for any seat at any time (game.js:456) | Empty unless it is that seat's turn in play (Game:302) | Same as Swift (Game:64) | Needs a decision (API) |
| D19 | "Why not this card" | Interface text: "You cannot play X. You must follow…", "for review while you decide whether to pick", "not your turn, Alice is to play" (ui.js:1765, 2327) | Engine `whyNot`: "Cards are for review while you decide whether to pick.", "It is not your turn; Alice is to play." (Game:317) | Same as Swift (Game:81) | Needs a decision (wording) |
| D20 | Table size outside 3 to 6 | `createGame` accepts it; the first deal throws and comes back `fatal` (game.js:90; seen for 2 and 7) | Clamped (Game:254) | Clamped (Game:11) | Needs a decision |
| D21 | Too few names | Name is undefined (game.js:34) | Padded from defaults (Game:271) | Same (Game:31) | Needs a decision |
| D22 | Option values | Strings, unchecked: any `allPass` but "leaster" redeals (game.js:267); any unknown difficulty plays as hard (ai.js:113) | Enums | Enums | Platform difference |
| D23 | Player and computer names | "MyPlayerName" and random nautical crew names (ui.js:16-31, 256) | "Player" and Ruth, Marta, Dale, Otis, Winnie… in fixed order (Shared/AppSettings.swift:16, 80). Engine default is You, Alice, Ben… (Game:15) | Same as Swift (Play/Settings.cs:29, 66; State:20) | Needs a decision. Native comments say this is the browser's list; for sheephead it is not |
| D24 | Changing rules mid-game | Difficulty, all-pass and all three doublers apply at the next deal, offline (ui.js:263, 483) | Only difficulty applies at the next deal (Session:319); rules need a new game | Same as Swift (Play/Games/SheepheadSession.cs:369) | Needs a decision. **Can change a game's outcome** |
| D25 | Random generator | `Math.random`, cannot be seeded (game.js:91, 117; ai.js:114, 115, 166, 167) | Injected SplitMix64 or system (Random:9) | Injected SplitMix64 or `Random.Shared` (Core/RandomSource.cs:9) | Needs a decision |
| D26 | Random integer | `floor(r * n)` (cards.js:83; game.js:117; ai.js:167) | `next % n` (Random:44) | `next % n` (Core/RandomSource.cs:46) | Needs a decision. Same seed gives a different deal; odds are the same in practice |
| D27 | Deck order before the shuffle | Clubs, spades, hearts, diamonds; ace down to seven within each (cards.js:8-10, 29) | Clubs, diamonds, hearts, spades; seven up to ace (Cards:10, 30; Card:133) | Same as Swift (Cards:30, 50; Core/Card.cs:20, 143) | Needs a decision. Same effect as D26 |
| D28 | Who is in a seat | human, bot, away (game.js:47; room.js sets away) | human, bot (Events:75) | human, bot (Core/Events.cs:61) | Needs a decision; online play needs away |
| D29 | "Nobody" in state | -1 for dealer, picker, partner; `seatToAct` returns -1 (game.js:57-64, 1053) | nil (Game:196-204, 289) | null (State:157-168; Game:54) | Platform difference |
| D30 | State field shapes | Cards are `{r,s,id}`; `dealt`, `pickedUp`, trick log and history hold id strings; `pickLog.action` is "pick" or "pass"; `events`; redeal doubler's player is -1 (game.js:54-85, 101, 250, 436, 537) | `Card` values throughout; `picked` Bool; `log`; player nil (Game:114-228) | As Swift, PascalCase JSON, phases "Idle"…"HandOver" (State:81-199) | Needs a decision |
| D31 | Result and hand record | `pickerPts`, `oppPts`, `buriedPts`, `mult`. Leasters have no label, points or mult; normal hands have no `winners`. Record has `numPlayers`, `revealInfo` (game.js:575, 697, 796) | `pickerPoints`, `opponentPoints`, `buriedPoints`, `multiplier`, all always present; leaster label "leaster"; `winners` always set; record has `reveal` (Game:145, 833, 916) | Same as Swift (State:113-147) | Needs a decision |
| D32 | What one seat may see | `view.js` allow-list; nothing else reaches a client | No projection: the full state is given to the interface, and `Review` applies the rule | Same as Swift | Needs a decision; required for native online play |
| D33 | Who may act for the AI | `AI.act` applies the move itself through doPick and the rest, past the gate (ai.js:294) | `decide` returns an action or nil, applied through the gate (AI:16) | Same as Swift (AI:18) | Platform difference (API) |
| D34 | How the AI knows its side | Reads `state.alone` and `state.partner`, only about its own seat (ai.js:183, 228; game.js:812-842) | Works it out from its own hand, bury and the reveal (AI:101-134) | Same as Swift (AI:104-140) | Not a behavior difference: same choice every time. Prefer the native form |
| D35 | Before the first deal | Status is empty (ui.js:1497); P says "No picker yet." (ui.js:1423) | "Ready to start." (Review:270); "The hand has not been dealt." (Review:127) | Same as Swift (Review:294, 134) | Needs a decision (wording) |
| D36 | Turn prompts | "Press H to hear your hand.", "then activate the Bury button.", "Press N or Enter on Deal next hand." (ui.js:1298-1307) | No key names: "then choose Bury.", "Choose Deal next hand." (Review:289) | Same as Swift (Review:308) | Intentional platform difference |
| D37 | Card label in the hand | Adds "card 1 of 6", "selected to bury", "cannot be played, You must follow…" (ui.js:2106-2117) | Engine label is card, "from the blind", partner meaning (Review:43); the session supplies the rest (Session:65) | Same engine label as Swift (Review:49) | Intentional platform difference |
| D38 | Blind reveal at hand end | Note, then cards as labeled images (ui.js:1919) | One sentence that also lists the blind and buried cards (Review:330), spoken by the session (Session:442) | Same sentence (Review:354), shown but deliberately not spoken (Play/Games/SheepheadSession.cs:148, 382) | Platform difference |
| D39 | Pause before computer moves | Every computer move, picks and passes included (ui.js:623) | Plays only (Session:404) | Plays only (Engine:28) | Needs a decision |
| D40 | Game log export and table notes | `transcript`, `note` (game.js:872, 1165) | None in the engine | None in the engine | Needs a decision |
| D41 | Rules help | No Doublers section in the rules page (index.html:444-506); the options carry the explanation | Has a Doublers section (Help:29) | Same as Swift (Help:35) | Needs a decision |

40 differences (D4 is a bug shared by all three).

**Outcome:** none of these changes legal play, dealing, scoring or an AI choice within a hand. D24 can change the score of later hands if options are changed mid-game. D25 to D27 mean a seed cannot be carried between JS and native. D20 stops a game from starting, but no interface offers those sizes.

## Confirmed identical

By running JS against C#, and by reading for Swift:
- Deals for 3, 4, 5 and 6 players: 10, 7, 6, 5 cards, two-card blind, 7D and 8D out at four, no partner at three.
- Dealer: first at random, then rotates, including on a redeal. Dealer draw comes before the shuffle. Left of the dealer picks first and leads.
- Blind goes unsorted to the front of the picker's hand. Any two cards may be buried, trump and the jack of diamonds included.
- Partner is always the jack of diamonds. There is no called ace or other calling. Revealed when played, or at scoring; alone if the picker holds or buries it.
- Trump and fail order, card points, following suit, trick winner, hand sorting.
- Leaster: fewest points among seats with a trick, ties to fewer tricks, then the lowest seat; blind to the last trick; pays n-1, others lose 1, times doublers.
- Scoring: 61 to win; 91 schneider; 30 or fewer schneider against the picker; multipliers 1, 2, 3 for wins and 2, 3, 4 for losses; stake 2 times the multiplier; partner gets a third, rounded down. Every result label came up in the runs.
- Doublers: black queens, red queens, redeal; each doubles; redeals do not stack.
- No end to the game in any version: hands go on until the player stops.
- AI: pick thresholds and hand values, bury choice, leading, following, leaster play. Easy adds up to 1.5 either way to the pick bar and plays a random card 28% of the time; normal adds up to 0.6 to the pick bar and otherwise plays as hard. Random numbers are drawn at the same points.
- Defaults: 5 players, leaster, normal, all doublers off, relaxed pace (4,000 ms).
- Card ids ("QC", "TD"), card names and descriptions.
- Every other event sentence, and the hand, trick, last trick, scores, status (after the first deal) and result headline sentences.

## What the JS engine needs from its host

- **Global object:** each file is a plain script that attaches to `window` if it exists, otherwise `globalThis`, as `SH`. Load order is cards, game, ai, then view. No modules or exports.
- **Math.random:** the dealer (game.js:117), the shuffle default (cards.js:81, used at game.js:91), and the AI (ai.js:114, 115, 166, 167). `C.shuffle` takes a generator but `deal` never passes one. This is the one change needed for seeded play.
- **Timers, Date, DOM, storage, network:** none in cards, game, ai or view. Pacing and timers are in ui.js and the room.
- **Language features:** ES5 plus `Set` (game.js:634), `Array.prototype.fill` (614, 670, 735, 747) and `JSON` (view.js). The comparison ran these four files in a bare Node `vm` context. JavaScriptCore and a .NET JS engine were not tried.
- **Stable sort:** the AI relies on it for ties when leading (ai.js:207, 214).
- **State:** plain data, changed in place. `state.history` and `state.events` grow for the life of a table.
- **config.js:** only the room's web address; the engine does not use it.

## Not verified

- Swift behavior at run time.
- The JS interface in a browser. Its review functions were run from the ui.js source against real views, without a page.
