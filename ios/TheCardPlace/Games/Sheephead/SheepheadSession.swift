import SwiftUI
import CardCore
import SharedTables
import SheepheadEngine

/// One game of sheephead, from the person's chair, on the shared rules. Runs
/// the computer players at the chosen pace, and turns every event into an
/// announcement and a log line.
///
/// Hidden information stays hidden: the state holds only what seat 0 is
/// entitled to know, and so do the review sentences.
@MainActor
@Observable
final class SheepheadSession: GameSession {
    static let me = 0

    /// What this seat may see of the table, brought up to date after every move.
    private(set) var state: SheepheadState
    private(set) var status = ""
    /// The blind and what was buried, in words, once the hand is over.
    private(set) var blindReveal = ""
    /// The rules' own table. Nil once it has broken, until a new game.
    private var table: SharedSheepheadTable?
    let announcer = Announcer()
    let gate = PaceGate()
    private let settings: AppSettings

    /// Newest first.
    private(set) var log: [LogEntry] = []
    private var lastEventId = 0
    /// The log's own numbering. Each table counts its events from one again,
    /// and the log is kept from game to game.
    private var logSerial = 0

    /// Cards chosen to bury, in the order chosen.
    private(set) var selected: [Card] = []

    /// The card VoiceOver should move to, and a counter so the same card can
    /// be asked for twice.
    private(set) var focusCard: String?
    private(set) var focusTick = 0

    /// The hand whose blind and bury have been read out, so they are said once.
    private var revealedHand = 0

    private var botTask: Task<Void, Never>?

    init(settings: AppSettings) {
        self.settings = settings
        state = SheepheadGame.createGame(Self.config(from: settings))
        openTable()
        runBots()
    }

    /// The shared rules' scripts, laid out in the app as they are in web/.
    private static let scripts = Bundle.main.bundleURL.appendingPathComponent("rules")

    /// A new table with the settings as they are now, and the first hand dealt.
    private func openTable() {
        lastEventId = 0
        revealedHand = 0
        do {
            let config = SharedSheephead.Config(Self.config(from: settings))
            let opened = try SharedSheepheadTable(config: config, scripts: Self.scripts, viewer: Self.me)
            table = opened
            try show(opened)
            apply(.start)
        } catch {
            fault("\(error)")
        }
    }

    private func show(_ table: SharedSheepheadTable) throws {
        state = table.state
        status = table.status
        blindReveal = try table.say("reveal")
    }

    // MARK: - what the screen shows

    var me: SheepheadPlayer { state.players[Self.me] }
    var isMyTurn: Bool { table?.seatToAct == Self.me }
    var isPicker: Bool { state.picker == Self.me }
    var pace: Pace { settings.pace(for: .sheephead) }
    /// How many cards the picker takes and buries: two at every table size.
    var buryCount: Int { state.spec.blind }

    private var legalPlays: [Card] {
        guard let table, state.phase == .play, isMyTurn else { return [] }
        return me.hand.filter { table.whyNot($0) == nil }
    }

    /// "trump" or "N pts": short enough to print on the face of the card.
    private func badge(_ card: Card) -> String {
        SheepheadCards.isTrump(card) ? "trump" : "\(SheepheadCards.points(card)) pts"
    }

    var handItems: [HandCardItem] {
        let hand = me.hand
        switch state.phase {
        case .bury where isPicker:
            return hand.map { c in
                // The label already says "from the blind"; the card's
                // mark says it too, and the button reads both. Take it out of
                // the description so it is spoken once, and shown on the face.
                let fromBlind = state.pickedUp.contains(c)
                var text = SheepheadReview.describe(c, in: state, seat: Self.me)
                if fromBlind { text = text.replacingOccurrences(of: ", from the blind", with: "") }
                return HandCardItem(card: c, description: text, badge: badge(c),
                                    selected: selected.contains(c),
                                    marked: fromBlind ? "from the blind" : nil)
            }
        case .play where isMyTurn:
            return hand.map { c in
                let why = table?.whyNot(c)
                return HandCardItem(card: c, description: SheepheadReview.describe(c, in: state, seat: Self.me),
                                    badge: badge(c),
                                    playable: why == nil,
                                    reason: why)
            }
        default:
            // Picking, waiting, somebody else burying: every card is readable and
            // nothing is marked unavailable. A tap says what to do instead.
            return hand.map { HandCardItem(card: $0, description: SheepheadReview.describe($0, in: state, seat: Self.me), badge: badge($0)) }
        }
    }

    /// The deal plus the blind, which the picker holds until the bury.
    var handCapacity: Int { state.spec.hand + state.spec.blind }

    var handHint: String {
        switch state.phase {
        case .bury: return isPicker ? "Selects this card to bury" : ""
        case .play: return isMyTurn ? "Plays this card" : ""
        default: return ""
        }
    }

    var trickPlays: [PlayedCard] {
        guard !state.trick.isEmpty else { return [] }
        let winning = state.trick[SheepheadGame.trickWinnerIndex(state.trick)]
        return state.trick.enumerated().map { i, p in
            var note: String? = nil
            if p.player == winning.player { note = "winning so far" }
            if i == 0 { note = note.map { "led, " + $0 } ?? "led" }
            return PlayedCard(id: "\(p.player)-\(p.card.id)", player: name(p.player), card: p.card,
                              description: SheepheadCards.describe(p.card), note: note)
        }
    }

    var lastTrickPlays: [PlayedCard] {
        guard let lt = state.lastTrick else { return [] }
        return lt.plays.map { p in
            var note: String? = nil
            if p.player == lt.winner {
                note = "took the trick, \(Prose.count(lt.points, "point"))"
                if lt.fromBlind > 0 { note! += " including \(lt.fromBlind) from the blind" }
            }
            return PlayedCard(id: "last-\(p.player)-\(p.card.id)", player: name(p.player), card: p.card,
                              description: SheepheadCards.describe(p.card), note: note)
        }
    }

    /// Player, role, tricks, points this hand, score. The roles come from the
    /// review's one disclosure rule: dealer always; picker once there is one;
    /// partner and alone only when the jack of diamonds has shown, or when the
    /// seat is your own.
    var playerRows: [[String]] {
        state.players.map { p in
            let roles = SheepheadReview.roleTags(state, of: p.index, seat: Self.me)
            return [p.name + (p.index == Self.me ? " (you)" : ""),
                    roles.isEmpty ? "none" : roles.joined(separator: ", "),
                    "\(p.tricksWon)", "\(p.points)", "\(p.score)"]
        }
    }

    var historyColumns: [String] { ["Hand", "Picker", "Partner", "Result"] + state.players.map(\.name) }
    var historyRows: [[String]] {
        state.history.map { h in
            let picker: String
            let partner: String
            if h.isLeaster {
                picker = "nobody, leaster"
                partner = "none"
            } else {
                picker = h.picker.map { h.names[$0] } ?? "nobody"
                partner = h.alone ? "alone" : (h.partner.map { h.names[$0] } ?? "none")
            }
            return ["\(h.handNumber)", picker, partner, h.result.label] + h.result.deltas.map { d in
                d > 0 ? "+\(d)" : "\(d)"
            }
        }
    }

    /// The blind as it was dealt, once the hand is over. Empty until then.
    var revealedBlind: [Card] {
        guard state.phase == .handOver, let dealt = state.dealt else { return [] }
        return dealt.blind
    }

    /// What the picker buried, once the hand is over. Empty in a leaster.
    var revealedBury: [Card] {
        guard state.phase == .handOver else { return [] }
        return state.buried
    }

    /// The button in the lower left corner, phase by phase. While picking it
    /// is Pass, the decision made most often; Pick up the blind sits beside it.
    var primary: GameControl {
        guard table != nil else {
            return GameControl("Start a new game", key: "n") { [unowned self] in newGame() }
        }
        switch state.phase {
        case .idle:
            return idle("Dealing")
        case .pick:
            guard isMyTurn else { return waiting(for: name(state.turn)) }
            return GameControl("Pass") { [unowned self] in pass() }
        case .bury:
            guard isPicker else { return waiting(for: name(state.picker ?? state.turn)) }
            return GameControl("Bury \(selected.count) of \(buryCount)", id: "bury",
                               enabled: selected.count == buryCount,
                               hint: "Choose \(Prose.number(buryCount)) cards first") { [unowned self] in burySelected() }
        case .play:
            return isMyTurn ? playACard : waiting(for: name(state.turn))
        case .handOver:
            return GameControl("Deal the next hand", key: "n") { [unowned self] in nextHand() }
        }
    }

    var secondary: [GameControl] {
        guard table != nil, state.phase == .pick, isMyTurn else { return [] }
        return [GameControl("Pick up the blind") { [unowned self] in pick() }]
    }

    var reviews: [ReviewItem] {
        [
            ReviewItem("Hand", key: "h") { [unowned self] in review("hand") },
            ReviewItem("Trick", key: "t") { [unowned self] in review("trick") },
            ReviewItem("Last trick", key: "l") { [unowned self] in review("lastTrick") },
            ReviewItem("Scores", key: "s") { [unowned self] in review("scores") },
            ReviewItem("Picker and partner", key: "p") { [unowned self] in review("picker") },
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

    /// Who the table is waiting on, for a refusal.
    private var waitingFor: String {
        let seat = table?.seatToAct ?? state.turn
        return "Not your turn. Waiting for \(name(seat))."
    }

    // MARK: - what the person does

    func tap(_ item: HandCardItem) {
        guard let table else {
            announcer.error(Self.brokenText)
            return
        }
        switch state.phase {
        case .pick:
            announcer.error(isMyTurn ? "Pick or pass first." : waitingFor)
        case .bury:
            guard isPicker else {
                announcer.error(waitingFor)
                return
            }
            if let i = selected.firstIndex(of: item.card) {
                selected.remove(at: i)
                announcer.request("\(item.card.name) removed. \(selectionSummary)")
            } else if selected.count >= buryCount {
                announcer.error("\(Prose.number(buryCount).capitalized) cards are already chosen: \(selected.spokenList). Remove one first.")
            } else {
                selected.append(item.card)
                announcer.request("\(item.card.name) chosen. \(selectionSummary)")
            }
        case .play:
            guard isMyTurn else {
                announcer.error(waitingFor)
                return
            }
            if let why = table.whyNot(item.card) {
                announcer.error("\(item.card.name) cannot be played: \(why).")
                return
            }
            apply(.play(item.card))
            runBots()
        case .handOver:
            announcer.error("The hand is over. Choose Deal the next hand.")
        case .idle:
            break
        }
    }

    var selectionSummary: String {
        let n = selected.count
        if n == 0 { return "No cards chosen yet." }
        return "\(Prose.number(n).capitalized) of \(Prose.number(buryCount)) chosen"
            + (n == buryCount ? ". Choose Bury to put them down." : ".")
    }

    func pick() {
        guard state.phase == .pick, isMyTurn else {
            announcer.error(waitingFor)
            return
        }
        selected = []
        apply(.pick)
        runBots()
    }

    func pass() {
        guard state.phase == .pick, isMyTurn else {
            announcer.error(waitingFor)
            return
        }
        apply(.pass)
        runBots()
    }

    func burySelected() {
        guard state.phase == .bury, isPicker else {
            announcer.error(waitingFor)
            return
        }
        guard selected.count == buryCount else {
            announcer.error("Choose exactly \(Prose.number(buryCount)) cards to bury. \(selectionSummary)")
            return
        }
        let cards = selected
        selected = []
        apply(.bury(cards))
        runBots()
    }

    func nextHand() {
        guard let table, table.canDeal else { return }
        // The computer's skill takes effect from the next hand.
        do {
            try table.configure(SharedSheephead.Changes(difficulty: settings.difficulty))
        } catch {
            fault("\(error)")
            return
        }
        apply(.nextHand)
        runBots()
    }

    /// The table as the settings describe it right now.
    private static func config(from settings: AppSettings) -> SheepheadConfig {
        let rules = settings.rules(for: .sheephead, default: SheepheadRulesOptions())
        let players = min(6, max(3, rules.players))
        return SheepheadConfig(names: settings.names(seats: players),
                               players: players,
                               difficulty: settings.difficulty,
                               allPass: rules.allPass,
                               blackQueenDoubler: rules.blackQueenDoubler,
                               redQueenDoubler: rules.redQueenDoubler,
                               redealDoubler: rules.redealDoubler)
    }

    func newGame() {
        botTask?.cancel()
        gate.cancel()
        selected = []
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

    /// One move through the rules, for either seat.
    private func move(_ action: SheepheadAction, seat: Int) -> ActionResult {
        guard let table else { return .faulted(Self.brokenText) }
        var r = table.apply(seat: seat, action)
        if r.ok {
            do { try show(table) } catch { r = .faulted("\(error)") }
        }
        if r.fault { fault(r.reason ?? "no cause given") }
        return r
    }

    @discardableResult
    private func apply(_ action: SheepheadAction) -> Bool {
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
            // The pause is for plays. A computer deciding to pick, pass or bury
            // is a sentence or two and does not need the table to wait.
            if state.phase == .play {
                await gate.wait(pace)
                if Task.isCancelled { return }
            }
            let action: SheepheadAction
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

    /// Say what is asked of you, and put VoiceOver on the first card you can
    /// play — or, while picking or burying, on the first card of the hand so
    /// it can be read before deciding.
    private func turnCameToMe() {
        switch state.phase {
        case .play where isMyTurn:
            announcer.say(status)
            if settings.autofocus {
                let legal = legalPlays
                let first = SheepheadCards.sortHand(me.hand).first { legal.contains($0) } ?? me.hand.first
                focus(first?.id)
            }
        case .pick where isMyTurn:
            announcer.say(status)
            if settings.autofocus { focus(me.hand.first?.id) }
        case .bury where isPicker:
            announcer.say(status)
            if settings.autofocus { focus(me.hand.first?.id) }
        case .handOver:
            if revealedHand != state.handNumber {
                revealedHand = state.handNumber
                announcer.say(blindReveal)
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

/// The rule options sheephead remembers between games.
struct SheepheadRulesOptions: Codable, Hashable {
    /// Three to six.
    var players: Int = 5
    var allPass: SheepheadConfig.AllPass = .leaster
    var blackQueenDoubler: Bool = false
    var redQueenDoubler: Bool = false
    var redealDoubler: Bool = false
}
