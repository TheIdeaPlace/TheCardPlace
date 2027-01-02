import SwiftUI
import CardCore
import HeartsEngine
import SharedTables

/// One game of hearts, from the person's chair, on the shared rules. Runs the
/// computer players at the chosen pace, and turns every event into an
/// announcement and a log line.
@MainActor
@Observable
final class HeartsSession: GameSession {
    static let me = 0

    /// What this seat may see of the table, brought up to date after every move.
    private(set) var state: HeartsState
    private(set) var status = ""
    /// The rules' own table. Nil once it has broken, until a new game.
    private var table: SharedHeartsTable?
    let announcer = Announcer()
    let gate = PaceGate()
    private let settings: AppSettings

    /// Newest first. Ids are the session's own count rather than the engine's,
    /// because a new game restarts the engine's log at one and the list would
    /// otherwise hold two entries with the same id.
    private(set) var log: [LogEntry] = []
    private var lastEventId = 0
    private var logSerial = 0

    /// Cards chosen to pass, in the order chosen.
    private(set) var selected: [Card] = []

    /// The card VoiceOver should move to, and a counter so the same card can
    /// be asked for twice.
    private(set) var focusCard: String?
    private(set) var focusTick = 0

    private var botTask: Task<Void, Never>?

    init(settings: AppSettings) {
        self.settings = settings
        state = HeartsGame.createGame(Self.config(from: settings))
        openTable()
        runBots()
    }

    /// The shared rules' scripts, laid out in the app as they are in web/.
    private static let scripts = Bundle.main.bundleURL.appendingPathComponent("rules")

    /// A new table with the settings as they are now, and its first hand dealt.
    private func openTable() {
        lastEventId = 0
        do {
            let opened = try SharedHeartsTable(config: Self.config(from: settings), scripts: Self.scripts, viewer: Self.me)
            table = opened
            show(opened)
            apply(.start)
        } catch {
            fault("\(error)")
        }
    }

    private func show(_ table: SharedHeartsTable) {
        state = table.state
        status = table.status
    }

    /// The table as the settings describe it right now.
    private static func config(from settings: AppSettings) -> HeartsConfig {
        let rules = settings.rules(for: .hearts, default: HeartsRulesOptions())
        return HeartsConfig(names: settings.names(seats: HeartsGame.seats),
                            difficulty: settings.difficulty,
                            pointsToWin: rules.pointsToWin)
    }

    // MARK: - what the screen shows

    var me: HeartsPlayer { state.players[Self.me] }
    var isMyTurn: Bool { state.phase == .play && table?.seatToAct == Self.me }
    var pace: Pace { settings.pace(for: .hearts) }

    var handItems: [HandCardItem] {
        let hand = me.hand
        guard let table else {
            return hand.map { HandCardItem(card: $0, description: HeartsCards.describe($0)) }
        }
        switch state.phase {
        case .passing:
            let passed = state.passing[Self.me] != nil
            return hand.map { c in
                HandCardItem(card: c, description: HeartsCards.describe(c),
                             playable: !passed,
                             reason: passed ? "you have already passed" : nil,
                             selected: selected.contains(c))
            }
        case .play where isMyTurn:
            return hand.map { c in
                let why = table.whyNot(c)
                return HandCardItem(card: c, description: HeartsCards.describe(c), playable: why == nil, reason: why)
            }
        default:
            return hand.map { HandCardItem(card: $0, description: HeartsCards.describe($0)) }
        }
    }

    var handCapacity: Int { HeartsGame.handSize }

    var handHint: String {
        guard table != nil else { return "" }
        switch state.phase {
        case .passing: return "Selects this card to pass"
        case .play: return isMyTurn ? "Plays this card" : ""
        default: return ""
        }
    }

    var trickPlays: [PlayedCard] {
        guard !state.trick.isEmpty else { return [] }
        var winning = state.trick[0]
        for p in state.trick.dropFirst() where HeartsCards.beats(p.card, winning.card) { winning = p }
        return state.trick.enumerated().map { i, p in
            var note: String? = nil
            if p.seat == winning.seat { note = "winning so far" }
            if i == 0 { note = note.map { "led, " + $0 } ?? "led" }
            return PlayedCard(id: "\(p.seat)-\(p.card.id)", player: name(p.seat), card: p.card,
                              description: HeartsCards.describe(p.card), note: note)
        }
    }

    var lastTrickPlays: [PlayedCard] {
        guard let lt = state.lastTrick else { return [] }
        return lt.cards.map { p in
            PlayedCard(id: "last-\(p.seat)-\(p.card.id)", player: name(p.seat), card: p.card,
                       description: HeartsCards.describe(p.card),
                       note: p.seat == lt.winner ? "took the trick" + HeartsGame.pointsTail(lt.points) : nil)
        }
    }

    var playerRows: [[String]] {
        state.players.map { p in
            [p.name + (p.index == Self.me ? " (you)" : ""), "\(p.score)", "\(p.takenPoints)", "\(p.taken.count / HeartsGame.seats)"]
        }
    }

    var historyColumns: [String] { ["Hand", "Pass"] + state.players.map(\.name) }
    var historyRows: [[String]] {
        state.history.map { h in
            ["\(h.deal)", h.passDirection.rawValue] + h.points.enumerated().map { i, pts in
                h.shooter == i ? "\(pts), shot the moon" : "\(pts)"
            }
        }
    }

    /// The button in the lower left corner, phase by phase.
    var primary: GameControl {
        guard table != nil else {
            return GameControl("Start a new game", key: "n") { [unowned self] in newGame() }
        }
        switch state.phase {
        case .idle:
            return idle("Dealing")
        case .passing:
            if state.passing[Self.me] != nil { return idle("Waiting for the others") }
            return GameControl("Pass \(selected.count) of \(HeartsGame.passCount)", id: "pass",
                               enabled: selected.count == HeartsGame.passCount,
                               hint: "Choose three cards first") { [unowned self] in passSelected() }
        case .play:
            return isMyTurn ? playACard : waiting(for: name(state.turn))
        case .handOver:
            return GameControl("Deal the next hand", key: "n") { [unowned self] in nextHand() }
        case .gameOver:
            return GameControl("Start a new game", key: "n") { [unowned self] in newGame() }
        }
    }

    var reviews: [ReviewItem] {
        [
            ReviewItem("Hand", key: "h") { [unowned self] in review("hand") },
            ReviewItem("Trick", key: "t") { [unowned self] in review("trick") },
            ReviewItem("Last trick", key: "l") { [unowned self] in review("lastTrick") },
            ReviewItem("Scores", key: "s") { [unowned self] in review("scores") },
            ReviewItem("Points so far", key: "p") { [unowned self] in review("pointsSoFar") },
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

    // MARK: - what the person does

    func tap(_ item: HandCardItem) {
        guard let table else {
            announcer.error(Self.brokenText)
            return
        }
        switch state.phase {
        case .passing:
            guard state.passing[Self.me] == nil else {
                announcer.error("You have already passed. Waiting for the others.")
                return
            }
            if let i = selected.firstIndex(of: item.card) {
                selected.remove(at: i)
                announcer.request("\(item.card.name) removed. \(selectionSummary)")
            } else if selected.count >= HeartsGame.passCount {
                announcer.error("Three cards are already chosen: \(selected.spokenList). Remove one first.")
            } else {
                selected.append(item.card)
                announcer.request("\(item.card.name) chosen. \(selectionSummary)")
            }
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

    var selectionSummary: String {
        let n = selected.count
        if n == 0 { return "No cards chosen yet." }
        return "\(Prose.number(n)) of three chosen" + (n == HeartsGame.passCount ? ". Choose Pass to send them." : ".")
    }

    func passSelected() {
        guard selected.count == HeartsGame.passCount else {
            announcer.error("Choose exactly three cards to pass. \(selectionSummary)")
            return
        }
        guard apply(.pass(selected)) else { return }
        selected = []
        runBots()
    }

    func nextHand() {
        guard table?.canDeal == true else { return }
        apply(.nextHand)
        runBots()
    }

    func newGame() {
        botTask?.cancel()
        gate.cancel()
        selected = []
        write("New game. Every score is back to nothing.")
        announcer.say("New game. Every score is back to nothing.")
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
        selected = []
        status = Self.brokenText
        write("Fault: \(cause)")
        // Nothing is said after it. The log has what was still waiting.
        announcer.clear()
        if speak { announcer.error(Self.brokenText) }
    }

    /// One move through the rules, for any seat.
    private func move(_ action: HeartsAction, seat: Int) -> ActionResult {
        guard let table else { return .faulted(Self.brokenText) }
        let r = table.apply(seat: seat, action)
        if r.ok { show(table) }
        if r.fault { fault(r.reason ?? "no cause given") }
        return r
    }

    @discardableResult
    private func apply(_ action: HeartsAction) -> Bool {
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
            if state.phase == .play {
                await gate.wait(pace)
                if Task.isCancelled { return }
            }
            let action: HeartsAction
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

    /// Say it is your turn, and put VoiceOver on the first card you can play.
    private func turnCameToMe() {
        guard isMyTurn else {
            if table != nil, state.phase == .passing, state.passing[Self.me] == nil, settings.autofocus {
                focus(me.hand.first?.id)
            }
            return
        }
        announcer.say(status)
        if settings.autofocus {
            let first = HeartsCards.sortHand(me.hand).first { table?.whyNot($0) == nil } ?? me.hand.first
            focus(first?.id)
        }
    }

    private func focus(_ id: String?) {
        guard let id else { return }
        focusCard = id
        focusTick += 1
    }
}

/// The rule options hearts remembers between games.
struct HeartsRulesOptions: Codable, Hashable {
    var pointsToWin: Int = 100
}
