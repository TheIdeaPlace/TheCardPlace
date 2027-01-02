import SwiftUI
import CardCore
import SharedTables
import SpadesEngine

/// One game of spades, from the person's chair, on the shared rules. Runs the
/// computer players at the chosen pace, and turns every event into an
/// announcement and a log line.
///
/// The person sits at seat 0 with seat 2 as their partner, against seats 1
/// and 3. Bidding goes once round the table; then thirteen tricks; then the
/// hand is scored by partnership.
@MainActor
@Observable
final class SpadesSession: GameSession {
    static let me = 0

    /// The accessibility focus id for the bid stepper — not a card, but the
    /// thing the person needs when it is their turn to bid.
    static let bidFocus = "bid"

    /// What this seat may see of the table, brought up to date after every move.
    private(set) var state: SpadesState
    private(set) var status = ""
    /// The rules' own table. Nil once it has broken, until a new game.
    private var table: SharedSpadesTable?
    let announcer = Announcer()
    let gate = PaceGate()
    private let settings: AppSettings

    /// Newest first.
    private(set) var log: [LogEntry] = []
    private var lastEventId = 0
    /// Log ids are the session's own count: a new game restarts the engine's
    /// log at one, and the list would otherwise hold two entries with one id.
    private var logSerial = 0

    /// The table as the settings describe it right now.
    private static func config(from settings: AppSettings) -> SpadesConfig {
        let rules = settings.rules(for: .spades, default: SpadesRulesOptions())
        return SpadesConfig(names: settings.names(seats: SpadesGame.seats),
                            difficulty: settings.difficulty,
                            pointsToWin: rules.pointsToWin)
    }

    /// The number on the bid stepper. Nil is a separate button, so this is
    /// never zero.
    var bidValue: Int = 3

    /// The card (or the bid stepper) VoiceOver should move to, and a counter
    /// so the same one can be asked for twice.
    private(set) var focusCard: String?
    private(set) var focusTick = 0

    private var botTask: Task<Void, Never>?

    init(settings: AppSettings) {
        self.settings = settings
        state = SpadesGame.createGame(Self.config(from: settings))
        openTable()
        // Bidding starts to the dealer's left, and the dealer is drawn; the
        // first to bid is as likely as not a computer.
        runBots()
    }

    /// The shared rules' scripts, laid out in the app as they are in web/.
    private static let scripts = Bundle.main.bundleURL.appendingPathComponent("rules")

    /// A new table with the settings as they are now, and its first hand dealt.
    private func openTable() {
        lastEventId = 0
        do {
            let opened = try SharedSpadesTable(config: Self.config(from: settings), scripts: Self.scripts, viewer: Self.me)
            table = opened
            show(opened)
            apply(.start)
        } catch {
            fault("\(error)")
        }
    }

    private func show(_ table: SharedSpadesTable) {
        state = table.state
        status = table.status
    }

    // MARK: - what the screen shows

    var me: SpadesPlayer { state.players[Self.me] }
    var partner: SpadesPlayer { state.players[SpadesGame.partnerOf(Self.me)] }
    var isMyTurn: Bool { table?.seatToAct == Self.me }
    var pace: Pace { settings.pace(for: .spades) }

    /// The bids the stepper offers: everything legal except nil, which has
    /// its own button. Empty when it is not our turn to bid.
    var bidRange: ClosedRange<Int> {
        let legal = (table?.legalBids ?? []).filter { $0 > 0 }
        guard let lo = legal.min(), let hi = legal.max() else { return 1...SpadesGame.handSize }
        return lo...hi
    }

    var handItems: [HandCardItem] {
        let hand = me.hand
        guard let table, state.phase == .play, isMyTurn else {
            // Bidding included: the whole hand is readable while you decide,
            // and nothing is marked unavailable.
            return hand.map { HandCardItem(card: $0, description: SpadesCards.describe($0), badge: badge($0)) }
        }
        return hand.map { c in
            let why = table.whyNot(c)
            return HandCardItem(card: c, description: SpadesCards.describe(c), badge: badge(c),
                                playable: why == nil, reason: why)
        }
    }

    private func badge(_ c: Card) -> String? {
        let r = SpadesCards.role(c)
        return r.isEmpty ? nil : r
    }

    var handCapacity: Int { SpadesGame.handSize }

    var handHint: String {
        switch state.phase {
        case .play: return isMyTurn ? "Plays this card" : ""
        default: return ""
        }
    }

    var trickPlays: [PlayedCard] {
        guard !state.trick.isEmpty, let winning = SpadesGame.trickWinner(state.trick) else { return [] }
        return state.trick.enumerated().map { i, p in
            var note: String? = nil
            if p.seat == winning.seat { note = "winning so far" }
            if i == 0 { note = note.map { "led, " + $0 } ?? "led" }
            return PlayedCard(id: "\(p.seat)-\(p.card.id)", player: name(p.seat), card: p.card,
                              description: SpadesCards.describe(p.card), note: note)
        }
    }

    var lastTrickPlays: [PlayedCard] {
        guard let lt = state.lastTrick else { return [] }
        return lt.cards.map { p in
            PlayedCard(id: "last-\(p.seat)-\(p.card.id)", player: name(p.seat), card: p.card,
                       description: SpadesCards.describe(p.card),
                       note: p.seat == lt.winner ? "took the trick" : nil)
        }
    }

    /// One row per partnership: the score, the bags, and this hand's contract
    /// and tricks. Your own side first.
    var sideRows: [[String]] {
        (0..<SpadesGame.teams).map { t in
            let bid = state.players.filter { $0.team == t }.allSatisfy { $0.bid == nil }
                ? "not yet" : "\(SpadesGame.contractOf(state, team: t))"
            return [SpadesGame.teamName(state, t), "\(state.scores[t])", "\(state.bags[t])",
                    bid, "\(SpadesGame.tricksOf(state, team: t))"]
        }
    }

    var playerRows: [[String]] {
        state.players.map { p in
            [p.name + (p.index == Self.me ? " (you)" : ""), bidWord(p.bid), "\(p.tricks)"]
        }
    }

    var historyColumns: [String] { ["Hand", "Dealer", SpadesGame.teamName(state, 0), SpadesGame.teamName(state, 1)] }
    var historyRows: [[String]] {
        state.history.map { h in
            ["\(h.deal)", name(h.dealer)] + (0..<SpadesGame.teams).map { t in
                "\(signed(h.delta[t])), score \(h.scores[t]), \(Prose.count(h.bags[t], "bag"))"
            }
        }
    }

    /// What the hand just played was worth, side by side, for the hand-over
    /// text. Your own side first.
    var handResult: String {
        guard let h = state.history.last else { return "" }
        return "\(SpadesGame.teamName(state, 0)) \(signed(h.delta[0])), \(SpadesGame.teamName(state, 1)) \(signed(h.delta[1]))."
    }

    /// The button in the lower left corner, phase by phase.
    var primary: GameControl {
        guard table != nil else {
            return GameControl("Start a new game", key: "n") { [unowned self] in newGame() }
        }
        switch state.phase {
        case .idle:
            return idle("Dealing")
        case .bidding:
            guard isMyTurn else { return waiting(for: name(state.turn)) }
            return GameControl("Bid \(bidValue)", id: "bid") { [unowned self] in bid() }
        case .play:
            return isMyTurn ? playACard : waiting(for: name(state.turn))
        case .handOver:
            return GameControl("Deal the next hand", key: "n") { [unowned self] in nextHand() }
        case .gameOver:
            return GameControl("Start a new game", key: "n") { [unowned self] in newGame() }
        }
    }

    /// Nil is its own button, beside the bid, so it can never be reached by
    /// stepping.
    var secondary: [GameControl] {
        guard state.phase == .bidding, isMyTurn else { return [] }
        return [GameControl("Bid nil", hint: "") { [unowned self] in bidNil() }]
    }

    var reviews: [ReviewItem] {
        [
            ReviewItem("Hand", key: "h") { [unowned self] in review("hand") },
            ReviewItem("Trick", key: "t") { [unowned self] in review("trick") },
            ReviewItem("Last trick", key: "l") { [unowned self] in review("lastTrick") },
            ReviewItem("Scores", key: "s") { [unowned self] in review("scores") },
            ReviewItem("Contract", key: "b") { [unowned self] in review("contract") },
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
            // The menu speaks what this answers with.
            fault("\(error)", speak: false)
            return Self.brokenText
        }
    }

    func name(_ seat: Int) -> String { state.players[seat].name }

    /// "nil" for a nil bid, the number otherwise, and a dash for nobody yet.
    func bidWord(_ bid: Int?) -> String {
        guard let bid else { return "not yet" }
        return bid == 0 ? "nil" : "\(bid)"
    }

    private func signed(_ n: Int) -> String { n >= 0 ? "+\(n)" : "\(n)" }

    // MARK: - what the person does

    func tap(_ item: HandCardItem) {
        guard let table else {
            announcer.error(Self.brokenText)
            return
        }
        switch state.phase {
        case .bidding:
            announcer.error("Bid first.")
        case .play:
            guard isMyTurn else {
                announcer.error("Not your turn. Waiting for \(name(state.turn)).")
                return
            }
            if let why = table.whyNot(item.card) {
                announcer.error("\(item.card.name) cannot be played: \(why).")
                return
            }
            apply(.play(item.card))
            runBots()
        default:
            break
        }
    }

    /// The number on the stepper.
    func bid() {
        bid(bidValue)
    }

    func bidNil() {
        bid(0)
    }

    private func bid(_ n: Int) {
        guard state.phase == .bidding else {
            announcer.error("Nobody is bidding.")
            return
        }
        guard isMyTurn else {
            announcer.error("Not your turn. Waiting for \(name(state.turn)) to bid.")
            return
        }
        if apply(.bid(n)) { runBots() }
    }

    func nextHand() {
        guard table?.canDeal == true else { return }
        apply(.nextHand)
        runBots()
    }

    func newGame() {
        botTask?.cancel()
        gate.cancel()
        write("A new game is ready.")
        announcer.say("A new game is ready.")
        // A new table, so rules changed in the settings sheet take effect
        // here, as the sheet promises.
        openTable()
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
    private func move(_ action: SpadesAction, seat: Int) -> ActionResult {
        guard let table else { return .faulted(Self.brokenText) }
        let r = table.apply(seat: seat, action)
        if r.ok { show(table) }
        if r.fault { fault(r.reason ?? "no cause given") }
        return r
    }

    @discardableResult
    private func apply(_ action: SpadesAction) -> Bool {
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

    /// New events into the log and, unless told to hold them, out loud.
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
            // The pause is between plays. A bid is one short sentence and
            // goes straight into the announcement queue.
            if state.phase == .play {
                await gate.wait(pace)
                if Task.isCancelled { return }
            }
            let action: SpadesAction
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

    /// Say it is your turn, and put VoiceOver where the decision is: on the
    /// bid stepper while bidding, on the first card you can play otherwise.
    private func turnCameToMe() {
        guard isMyTurn else { return }
        switch state.phase {
        case .bidding:
            bidValue = min(max(bidValue, bidRange.lowerBound), bidRange.upperBound)
            announcer.say(status)
            if settings.autofocus { focus(Self.bidFocus) }
        case .play:
            announcer.say(status)
            if settings.autofocus {
                let first = SpadesCards.sortHand(me.hand).first { table?.whyNot($0) == nil } ?? me.hand.first
                focus(first?.id)
            }
        default:
            break
        }
    }

    private func focus(_ id: String?) {
        guard let id else { return }
        focusCard = id
        focusTick += 1
    }
}

/// The rule options spades remembers between games. The web settings dialog
/// offers only the target score; bags and nil stay at the table's defaults.
struct SpadesRulesOptions: Codable, Hashable {
    var pointsToWin: Int = 500
}
