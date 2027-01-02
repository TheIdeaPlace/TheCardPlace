import SwiftUI
import CardCore
import EuchreEngine
import SharedTables

/// One game of euchre, from the person's chair, on the shared rules. Runs the
/// computer players at the chosen pace, and turns every event into an
/// announcement and a log line.
///
/// Two things are euchre's own. Trump is unknown for the whole of the
/// bidding, so the hand is described plainly then and with its bowers once a
/// suit is made — and in round one every card says what it WOULD be if the
/// upcard's suit were ordered, which is the question the bid turns on. And
/// while somebody plays alone the person may be sitting out, in which case the
/// whole hand is played by the others and the session only watches.
@MainActor
@Observable
final class EuchreSession: GameSession {
    static let me = 0

    /// What this seat may see of the table, brought up to date after every move.
    private(set) var state: EuchreState
    private(set) var status = ""
    /// Who won the hand and how, and what was face down. Empty while a hand is
    /// in progress: nothing is shown that the rules have not said.
    private(set) var handResult = ""
    private(set) var revealText: String?
    /// The rules' own table. Nil once it has broken, until a new game.
    private var table: SharedEuchreTable?
    let announcer = Announcer()
    let gate = PaceGate()
    private let settings: AppSettings

    /// Newest first.
    private(set) var log: [LogEntry] = []
    private var lastEventId = 0
    private var logSerial = 0

    /// The "Go alone" switch in the naming round. Applied to the next call.
    var goAlone = false

    /// The card VoiceOver should move to, and a counter so the same card can
    /// be asked for twice.
    private(set) var focusCard: String?
    private(set) var focusTick = 0

    /// The last hand whose face-down cards were read out.
    private var revealedHand = 0

    private var botTask: Task<Void, Never>?

    init(settings: AppSettings) {
        self.settings = settings
        state = EuchreGame.createGame(Self.config(from: settings))
        openTable()
        runBots()
    }

    /// The shared rules' scripts, laid out in the app as they are in web/.
    private static let scripts = Bundle.main.bundleURL.appendingPathComponent("rules")

    /// A new table with the settings as they are now, and its first hand dealt.
    private func openTable(match: SharedEuchre.Match? = nil) {
        lastEventId = 0
        do {
            let config = SharedEuchre.Config(Self.config(from: settings), match: match)
            let opened = try SharedEuchreTable(config: config, scripts: Self.scripts, viewer: Self.me)
            table = opened
            try show(opened)
            apply(.start)
        } catch {
            fault("\(error)")
        }
    }

    private func show(_ table: SharedEuchreTable) throws {
        state = table.state
        status = table.status
        handResult = try table.say("result")
        let reveal = try table.say("reveal")
        revealText = reveal.isEmpty ? nil : reveal
    }

    private static func config(from settings: AppSettings) -> EuchreConfig {
        let rules = settings.rules(for: .euchre, default: EuchreRulesOptions())
        return EuchreConfig(names: settings.names(seats: EuchreGame.seats),
                            difficulty: settings.difficulty,
                            pointsToWin: rules.pointsToWin,
                            stickTheDealer: rules.stickTheDealer,
                            allowAlone: rules.allowAlone)
    }

    // MARK: - what the screen shows

    var me: EuchrePlayer { state.players[Self.me] }
    var isMyTurn: Bool { table?.seatToAct == Self.me }
    var isDealer: Bool { state.dealer == Self.me }
    var isSittingOut: Bool { state.sittingOut == Self.me }
    var pace: Pace { settings.pace(for: .euchre) }
    var allowAlone: Bool { state.config.allowAlone }
    var stickTheDealer: Bool { state.config.stickTheDealer }

    /// Stick the dealer, and it has come round to us: Pass is refused.
    var mustCall: Bool { state.phase == .bid2 && isDealer && stickTheDealer }

    /// The suits that may be named in round two: anything but the turned-down one.
    var callableSuits: [Suit] { EuchreCards.suits.filter { $0 != state.deniedSuit } }

    /// Who the table is waiting for, or nobody.
    var waitingFor: String? { table?.seatToAct.map(name) }

    var partnerName: String { name(EuchreGame.partnerOf(Self.me)) }
    var makerName: String { state.maker.map(name) ?? "the maker" }

    /// The hand, trump first once there is a trump, otherwise by suit — the
    /// order the engine reads it in. Every card is a button in every phase;
    /// only on our turn to play does a card say it cannot be played, and why.
    var handItems: [HandCardItem] {
        let trump = state.trump
        let hand = EuchreCards.sortHand(me.hand, trump: trump)
        return hand.map { c in
            var item = HandCardItem(card: c, description: EuchreCards.describe(c, trump: trump), badge: badge(c))
            switch state.phase {
            case .bid1:
                if let up = state.upcard { item.marked = prospect(c, trump: up.suit) }
            case .play where isSittingOut:
                item.marked = "out of play"
            case .play where isMyTurn:
                if let why = table?.whyNot(c) {
                    item.playable = false
                    item.reason = why
                }
            default:
                break
            }
            return item
        }
    }

    /// Five, and six for the dealer while choosing what to put back.
    var handCapacity: Int { EuchreGame.handSize + 1 }

    var handHint: String {
        switch state.phase {
        case .discard where isDealer: return "Puts this card back"
        case .play where isMyTurn: return "Plays this card"
        default: return ""
        }
    }

    /// "right bower", "left bower", "trump": the role with its explanation
    /// trimmed off, for the face of the card. The full role is in the label.
    private func badge(_ c: Card) -> String? {
        let role = EuchreCards.role(c, trump: state.trump)
        guard let short = role.split(separator: ",").first, !short.isEmpty else { return nil }
        return String(short)
    }

    /// What a card would be if the upcard's suit were trump.
    private func prospect(_ c: Card, trump: Suit) -> String? {
        switch EuchreCards.bower(c, trump: trump) {
        case .right: return "would be the right bower"
        case .left: return "would be the left bower"
        case nil: return EuchreCards.isTrump(c, trump: trump) ? "would be trump" : nil
        }
    }

    var trickPlays: [PlayedCard] {
        guard !state.trick.isEmpty else { return [] }
        let winning = EuchreGame.trickWinnerIndex(state.trick, trump: state.trump)
        return state.trick.enumerated().map { i, p in
            var note: String? = nil
            if i == winning { note = "winning so far" }
            if i == 0 { note = note.map { "led, " + $0 } ?? "led" }
            return PlayedCard(id: "\(p.player)-\(p.card.id)", player: name(p.player), card: p.card,
                              description: EuchreCards.describe(p.card, trump: state.trump), note: note)
        }
    }

    var lastTrickPlays: [PlayedCard] {
        guard let lt = state.lastTrick else { return [] }
        return lt.plays.map { p in
            PlayedCard(id: "last-\(p.player)-\(p.card.id)", player: name(p.player), card: p.card,
                       description: EuchreCards.describe(p.card, trump: state.trump),
                       note: p.player == lt.winner ? "took the trick" : nil)
        }
    }

    /// The face-down cards, once the hand is over: the upcard, what the
    /// dealer put back, and the kitty.
    var revealCards: [PlayedCard] {
        guard revealText != nil, let dealt = state.dealt else { return [] }
        let trump = state.trump
        var rows = [PlayedCard(id: "up-\(dealt.upcard.id)", player: "Upcard", card: dealt.upcard,
                               description: EuchreCards.describe(dealt.upcard, trump: trump),
                               note: state.upcardStatus == .turnedDown ? "turned down" : (state.discard != nil ? "taken by \(name(state.dealer ?? 0))" : nil))]
        if let d = state.discard {
            rows.append(PlayedCard(id: "down-\(d.id)", player: "Put back", card: d,
                                   description: EuchreCards.describe(d, trump: trump)))
        }
        rows += dealt.kitty.map {
            PlayedCard(id: "kitty-\($0.id)", player: "Kitty", card: $0, description: EuchreCards.describe($0, trump: trump))
        }
        return rows
    }

    // MARK: tables

    static let sideColumns = ["Side", "Score", "Tricks this hand", "Games won"]

    /// Scores belong to a side in euchre, so the table has two rows, not four.
    var sideRows: [[String]] {
        [0, 1].map { t in
            [sideName(t), "\(state.scores[t])", "\(sideTricks(t))", "\(state.gamesWon[t])"]
        }
    }

    static let playerColumns = ["Player", "Role", "Tricks"]

    var playerRows: [[String]] {
        state.players.map { p in
            let roles = EuchreReview.roleTags(state, p.index, seat: Self.me)
            return [p.name + (p.index == Self.me ? " (you)" : ""),
                    roles.isEmpty ? "none" : roles.joined(separator: ", "),
                    "\(p.tricksWon)"]
        }
    }

    static let historyColumns = ["Hand", "Dealer", "Trump", "Maker", "Result"]

    var historyRows: [[String]] {
        state.history.map { h in
            let maker = h.maker.map { name($0) + (h.alone ? ", alone" : "") } ?? "nobody"
            return ["\(h.handNumber)", name(h.dealer), h.trump?.name ?? "none", maker,
                    h.result.thrownIn ? "thrown in" : h.result.label]
        }
    }

    func sideName(_ team: Int) -> String {
        team == EuchreGame.teamOf(Self.me) ? "You and \(partnerName)" : EuchreGame.sideWords(state, team: team)
    }

    func sideTricks(_ team: Int) -> Int {
        state.players.filter { EuchreGame.teamOf($0.index) == team }.reduce(0) { $0 + $1.tricksWon }
    }

    /// The button in the lower left corner, phase by phase. While bidding it
    /// is Pass, the decision made most often; ordering up and calling a suit
    /// are the choices beside it.
    var primary: GameControl {
        guard table != nil else {
            return GameControl("Start a new game", key: "n") { [unowned self] in newGame() }
        }
        switch state.phase {
        case .idle:
            return idle("Dealing")
        case .bid1:
            guard isMyTurn else { return waiting(for: waitingFor ?? "the table") }
            return GameControl("Pass") { [unowned self] in pass() }
        case .bid2:
            guard isMyTurn else { return waiting(for: waitingFor ?? "the table") }
            // Under stick the dealer, Pass is dimmed and the engine refuses it
            // in the rule's own words.
            return GameControl("Pass", enabled: !mustCall,
                               hint: "Stick the dealer: you must name a suit") { [unowned self] in pass() }
        case .discard:
            return isDealer ? idle("Put a card back", hint: "Choose the card from your hand")
                            : waiting(for: waitingFor ?? "the dealer")
        case .play:
            if isSittingOut { return waiting(for: waitingFor ?? "the others") }
            return isMyTurn ? playACard : waiting(for: name(state.turn))
        case .handOver:
            return GameControl("Deal the next hand", key: "n") { [unowned self] in nextHand() }
        case .gameOver:
            return GameControl("Start a new game", key: "n") { [unowned self] in newGame() }
        }
    }

    /// The bids that are not Pass: order it up (alone or not) in round one,
    /// call a suit in round two.
    var secondary: [GameControl] {
        guard isMyTurn else { return [] }
        switch state.phase {
        case .bid1:
            let verb = isDealer ? "Pick it up" : "Order it up"
            var out = [GameControl(verb) { [unowned self] in orderUp(alone: false) }]
            if allowAlone {
                out.append(GameControl("\(verb) and go alone") { [unowned self] in orderUp(alone: true) })
            }
            return out
        case .bid2:
            return callableSuits.map { suit in
                GameControl("Call \(suit.lowerName)") { [unowned self] in callSuit(suit) }
            }
        default:
            return []
        }
    }

    var reviews: [ReviewItem] {
        [
            ReviewItem("Hand", key: "h") { [unowned self] in review("hand") },
            ReviewItem("Trick", key: "t") { [unowned self] in review("trick") },
            ReviewItem("Last trick", key: "l") { [unowned self] in review("lastTrick") },
            ReviewItem("Scores", key: "s") { [unowned self] in review("scores") },
            ReviewItem("Trump and partner", key: "p") { [unowned self] in review("trump") },
            ReviewItem("Cards played", key: "c") { [unowned self] in review("cardsPlayed") },
            ReviewItem("Play order", key: "o") { [unowned self] in review("playOrder") },
            ReviewItem("Who is here", key: "w") { [unowned self] in review("who") },
            ReviewItem("Status") { [unowned self] in status }
        ]
    }

    /// A sentence from the shared rules, by its name in words.js.
    private func review(_ which: String) -> String {
        guard let table else { return Self.brokenText }
        do {
            return try table.say(which)
        } catch {
            // Whoever asked speaks what this answers with.
            fault("\(error)", speak: false)
            return Self.brokenText
        }
    }

    func name(_ seat: Int) -> String { state.players[seat].name }

    // MARK: - what the person does

    func tap(_ item: HandCardItem) {
        guard let table else {
            announcer.error(Self.brokenText)
            return
        }
        switch state.phase {
        case .idle:
            announcer.error("No hand has been dealt yet.")
        case .bid1, .bid2:
            if isMyTurn {
                announcer.error("Bid first.")
            } else {
                announcer.error("Not your turn. Waiting for \(name(state.turn)).")
            }
        case .discard:
            guard isDealer else {
                announcer.error("Not your turn. Waiting for \(name(state.dealer ?? state.turn)) to put a card back.")
                return
            }
            if apply(.discard(item.card)) { runBots() }
        case .play:
            if isSittingOut {
                announcer.error("You are sitting out this hand while \(makerName) plays alone.")
                return
            }
            guard isMyTurn else {
                announcer.error("Not your turn. Waiting for \(name(state.turn)).")
                return
            }
            if let why = table.whyNot(item.card) {
                announcer.error("\(item.card.name) cannot be played: \(why).")
                return
            }
            if apply(.play(item.card)) { runBots() }
        case .handOver:
            announcer.error("The hand is over. Choose Deal the next hand.")
        case .gameOver:
            announcer.error("The game is over. Choose Start a new game.")
        }
    }

    /// Round one: take the upcard's suit. The dealer "picks it up".
    func orderUp(alone: Bool) {
        if apply(.orderUp(alone: alone && allowAlone)) { runBots() }
    }

    /// Round two: name a suit, alone if the switch is on.
    func callSuit(_ suit: Suit) {
        if apply(.callSuit(suit, alone: goAlone && allowAlone)) {
            goAlone = false
            runBots()
        }
    }

    func pass() {
        if apply(.pass) { runBots() }
    }

    func nextHand() {
        guard let table, table.canDeal, state.phase == .handOver else { return }
        goAlone = false
        // The computer players' skill takes effect from the next hand.
        do {
            try table.configure(["difficulty": settings.difficulty.rawValue])
        } catch {
            fault("\(error)")
            return
        }
        apply(.nextHand)
        runBots()
    }

    /// A fresh game with the rules as they are now set. The record of games
    /// won carries on; the scores do not.
    func newGame() {
        botTask?.cancel()
        gate.cancel()
        goAlone = false
        revealedHand = 0
        // A finished game is followed by the next one, and the deal moves on.
        // Starting over part way through plays the same game again.
        let over = state.phase == .gameOver
        openTable(match: SharedEuchre.Match(gamesWon: state.gamesWon, gameNumber: state.gameNumber + (over ? 1 : 0),
                                            dealer: over ? state.dealer : nil))
        runBots()
    }

    func stop() {
        botTask?.cancel()
        gate.cancel()
        announcer.clear()
    }

    // MARK: - the rules

    static let brokenText = "The game hit a fault and can't continue. Start a new game."

    /// The table can't be trusted any more. Stop, say so, and offer a new game,
    /// rather than wait for a move that will never come.
    private func fault(_ cause: String, speak: Bool = true) {
        botTask?.cancel()
        gate.cancel()
        table = nil
        status = Self.brokenText
        write("Fault: \(cause)")
        // Nothing is said after it. The log has what was still waiting.
        announcer.clear()
        if speak { announcer.error(Self.brokenText) }
    }

    /// One move through the rules, for any seat.
    private func move(_ action: EuchreAction, seat: Int) -> ActionResult {
        guard let table else { return .faulted(Self.brokenText) }
        var r = table.apply(seat: seat, action)
        if r.ok {
            do { try show(table) } catch { r = .faulted("\(error)") }
        }
        if r.fault { fault(r.reason ?? "no cause given") }
        return r
    }

    @discardableResult
    private func apply(_ action: EuchreAction) -> Bool {
        let r = move(action, seat: Self.me)
        if r.ok {
            drain(batch: false)
        } else if !r.fault {
            announcer.error(r.reason?.asSentence ?? "That was refused.")
        }
        return r.ok
    }

    private func write(_ text: String) {
        logSerial += 1
        log.insert(LogEntry(id: logSerial, text: text), at: 0)
    }

    /// New events — including the ones only this seat is told — into the
    /// log and, unless told to hold them, out loud.
    @discardableResult
    private func drain(batch: Bool) -> [String] {
        let fresh = state.log.events(for: Self.me, since: lastEventId)
        guard !fresh.isEmpty else { return [] }
        lastEventId = fresh.last!.id
        for e in fresh { write(e.text) }
        let texts = fresh.map(\.text)
        if !batch { announcer.say(batch: texts) }
        return texts
    }

    private func runBots() {
        botTask?.cancel()
        botTask = Task { [weak self] in
            await self?.driveBots()
        }
    }

    /// Bids, discards and plays for every computer seat until the table is
    /// waiting on the person or on nobody. The pace applies to plays only —
    /// a bid is a sentence, and the announcer already spaces sentences out.
    private func driveBots() async {
        var held: [String] = []
        // A run of plays is gathered into one message when there is no time
        // between them to say each, or when the player asked for that — but
        // never at Wait-for-me, where every press of Continue must say what
        // it did.
        let batching = pace == .immediate || (!settings.speakEveryPlay && pace != .waitForMe)
        while !Task.isCancelled,
              let seat = table?.seatToAct,
              state.players[seat].occupant == .bot {
            if state.phase == .play {
                await gate.wait(pace)
                if Task.isCancelled { return }
            }
            let action: EuchreAction
            do {
                guard let chosen = try table?.decide(seat: seat) else {
                    fault("the computer could not find a move")
                    break
                }
                action = chosen
            } catch {
                fault("\(error)")
                break
            }
            let r = move(action, seat: seat)
            if !r.ok {
                if !r.fault { fault("the computer's move was refused: \(r.reason ?? "no reason given")") }
                break
            }
            if batching {
                held += drain(batch: true)
            } else {
                drain(batch: false)
            }
        }
        guard table != nil else { return }
        if !held.isEmpty { announcer.say(batch: held) }
        turnCameToMe()
    }

    /// Say what the table wants from us, and put VoiceOver on the first card
    /// we can act on. Between hands, read out what was face down.
    private func turnCameToMe() {
        switch state.phase {
        case .bid1, .bid2:
            guard isMyTurn else { return }
            announcer.say(review("prompt"))
            if settings.autofocus { focus(handItems.first?.id) }
        case .discard:
            // The rules have already said "You took the upcard. Choose a card to put back."
            guard isDealer else { return }
            if settings.autofocus { focus(handItems.first?.id) }
        case .play:
            guard isMyTurn else { return }
            announcer.say(review("prompt"))
            if settings.autofocus {
                let first = handItems.first { $0.playable } ?? handItems.first
                focus(first?.id)
            }
        case .handOver, .gameOver:
            if revealedHand != state.handNumber, let reveal = revealText {
                revealedHand = state.handNumber
                announcer.say(reveal)
            }
        case .idle:
            break
        }
    }

    private func focus(_ id: String?) {
        guard let id else { return }
        focusCard = id
        focusTick += 1
    }
}

/// The rule options euchre remembers between games.
struct EuchreRulesOptions: Codable, Hashable {
    var pointsToWin: Int = 10
    var stickTheDealer: Bool = false
    var allowAlone: Bool = true
}
