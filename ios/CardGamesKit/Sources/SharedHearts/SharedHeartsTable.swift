import CardCore
import Foundation
import HeartsEngine
import SharedRules

/// One table of hearts run by the shared rules (`web/hearts/js`). It decides nothing. It passes
/// actions to the rules and, after each one, fills in `state` from what the viewer's seat may see,
/// so the screen can't come to depend on anything an online table wouldn't send.
///
/// Make a new one for each game. Once `apply` answers with a fault, or anything here throws, the
/// table is finished: make another.
public final class SharedHeartsTable {
    /// The table as the viewer sees it. Everybody else's hand is empty, and a pass shows only that
    /// it was made.
    public private(set) var state: HeartsState
    public private(set) var seatToAct: Int?
    public private(set) var canDeal = false
    /// The status line for the viewer.
    public private(set) var status = ""

    let rules: SharedRules
    private let viewer: Int
    private var heard = -1
    private var legal = Legal(cards: [], refusals: [:])

    /// - Parameters:
    ///   - scripts: a folder laid out as `web/` is.
    ///   - random: for tests that need particular cards. Left out, the system's generator is used.
    public init(config: HeartsConfig, scripts: URL, viewer: Int = 0, random: (() -> Double)? = nil) throws {
        self.viewer = viewer
        state = HeartsGame.createGame(config)
        rules = try SharedRules(game: "hearts", scripts: scripts, random: random)
        try rules.create(config: Self.write(Setup(names: config.names, pointsToWin: config.pointsToWin,
                                                  difficulty: config.difficulty.rawValue)))
        try refresh()
    }

    public func apply(seat: Int, _ action: HeartsAction) -> ActionResult {
        do {
            let answer: Answer = try Self.read(rules.apply(seat: seat, action: Self.write(WireAction(action))))
            if answer.fatal == true { return .faulted(answer.reason ?? "the game cannot continue") }
            guard answer.ok else { return .refused(answer.reason ?? "that was refused") }
            try refresh()
            return .ok
        } catch {
            return .faulted("\(error)")
        }
    }

    /// The computer's move for a seat, or nil when it has nothing to decide.
    public func decide(seat: Int) throws -> HeartsAction? {
        let action: WireAction? = try Self.read(rules.decide(seat: seat))
        return try action?.action()
    }

    /// Why the viewer can't play a card they hold, in the rule's words. Nil when they can.
    public func whyNot(_ card: Card) -> String? {
        legal.cards.contains(card.id) ? nil : legal.refusals[card.id] ?? "not your turn"
    }

    /// A review sentence for the viewer, by its name in `words.js`.
    public func say(_ which: String) throws -> String { try rules.say(which, seat: viewer) }

    // MARK: - filling in the state

    private func refresh() throws {
        let v: View = try Self.read(rules.view(seat: viewer))
        var s = state
        s.phase = try Self.named(v.phase)
        s.players = try v.players.map { p in
            HeartsPlayer(index: p.index, name: p.name, occupant: p.occupant == "human" ? .human : .bot,
                         hand: try p.index == viewer ? p.hand.map { try $0.card() } : [],
                         taken: try p.taken.map { try $0.card() }, score: p.score, handPoints: p.handPoints)
        }
        s.dealNumber = v.dealNumber
        s.passDirection = try Self.named(v.passDir)
        s.passing = v.passedIn.map { $0 ? [] : nil }
        s.received = try v.players.map { try $0.index == viewer ? v.received?.map { try $0.card() } : nil }
        s.turn = v.turn
        s.leader = v.leader
        s.trick = try v.trick.map { try $0.play() }
        s.tricksPlayed = v.tricksPlayed
        s.heartsBroken = v.heartsBroken
        s.lastTrick = try v.lastTrick.map {
            HeartsLastTrick(cards: try $0.cards.map { try $0.play() }, winner: $0.winner, points: $0.points)
        }
        s.history = try v.history.map {
            HeartsHandRecord(deal: $0.deal, passDirection: try Self.named($0.passDir), points: $0.points,
                             shooter: $0.shooter < 0 ? nil : $0.shooter, scores: $0.scores)
        }
        s.winner = v.winner < 0 ? nil : v.winner

        let news: Heard = try Self.read(rules.events(seat: viewer, since: heard))
        for e in news.events {
            let kind: GameEvent.Kind = try Self.named(e.kind)
            // A "you" line was written for this seat alone.
            s.log.add(kind, e.text, seat: e.seat, cards: try e.card.map { [try Self.card($0)] } ?? [],
                      audience: kind == .you ? viewer : nil)
        }
        let acting = try rules.seatToAct()
        let deals = try rules.canDeal()
        let moves: Legal = try Self.read(rules.legal(seat: viewer))
        let line = try rules.say("status", seat: viewer)

        // Kept together, once all of it has been read.
        state = s
        heard = news.next
        seatToAct = acting < 0 ? nil : acting
        canDeal = deals
        legal = moves
        status = line
    }

    // MARK: - the JSON, as view.js and host.js write it

    private struct Setup: Encodable {
        let names: [String]
        let pointsToWin: Int
        let difficulty: String
    }

    private struct Answer: Decodable {
        let ok: Bool
        let reason: String?
        let fatal: Bool?
    }

    private struct Legal: Decodable {
        let cards: Set<String>
        let refusals: [String: String]
    }

    private struct Heard: Decodable {
        struct Event: Decodable {
            let kind: String
            let text: String
            let seat: Int?
            let card: String?
        }
        let events: [Event]
        let next: Int
    }

    private struct WireAction: Codable {
        let type: String
        var card: String?
        var cards: [String]?

        init(_ action: HeartsAction) {
            switch action {
            case .start: type = "start"
            case .pass(let chosen): type = "pass"; cards = chosen.ids
            case .play(let played): type = "play"; card = played.id
            case .nextHand: type = "nextHand"
            // The shared rules have no such action: a new game is a new table.
            case .newGame: type = "newGame"
            }
        }

        func action() throws -> HeartsAction {
            if type == "pass", let cards { return .pass(try cards.map(SharedHeartsTable.card)) }
            if type == "play", let card { return .play(try SharedHeartsTable.card(card)) }
            throw SharedRules.Problem.script("the computer chose \"\(type)\"")
        }
    }

    private struct WireCard: Decodable {
        let id: String?
        func card() throws -> Card { try SharedHeartsTable.card(id ?? "") }
    }

    private struct WirePlay: Decodable {
        let seat: Int
        let card: WireCard
        func play() throws -> HeartsTrickPlay { HeartsTrickPlay(seat: seat, card: try card.card()) }
    }

    private struct View: Decodable {
        struct Player: Decodable {
            let index: Int
            let name: String
            let occupant: String
            let score: Int
            let handPoints: Int
            let hand: [WireCard]
            let taken: [WireCard]
        }
        struct Trick: Decodable {
            let cards: [WirePlay]
            let winner: Int
            let points: Int
        }
        struct Hand: Decodable {
            let deal: Int
            let passDir: String
            let points: [Int]
            let shooter: Int
            let scores: [Int]
        }
        let phase: String
        let players: [Player]
        let turn: Int
        let leader: Int
        let dealNumber: Int
        let passDir: String
        let passedIn: [Bool]
        let received: [WireCard]?
        let trick: [WirePlay]
        let tricksPlayed: Int
        let heartsBroken: Bool
        let lastTrick: Trick?
        let history: [Hand]
        let winner: Int
    }

    private static func card(_ id: String) throws -> Card {
        guard let card = Card(id: id) else { throw SharedRules.Problem.script("there is no card \"\(id)\"") }
        return card
    }

    private static func named<T: RawRepresentable>(_ name: String) throws -> T where T.RawValue == String {
        guard let value = T(rawValue: name) else { throw SharedRules.Problem.script("\(T.self) has no \"\(name)\"") }
        return value
    }

    private static func read<T: Decodable>(_ json: String) throws -> T {
        try JSONDecoder().decode(T.self, from: Data(json.utf8))
    }

    private static func write<T: Encodable>(_ value: T) throws -> String {
        String(decoding: try JSONEncoder().encode(value), as: UTF8.self)
    }
}
