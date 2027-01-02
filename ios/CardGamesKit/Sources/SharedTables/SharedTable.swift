import CardCore
import Foundation
import SharedRules

/// What one game adds to `SharedTable`: how its state, settings and actions are written.
public protocol SharedGame {
    associatedtype State
    associatedtype Action
    /// Encoded as it is, so its names have to be the ones the game's JavaScript uses.
    associatedtype Config: Encodable
    /// What a seat may see, as the game's view.js writes it.
    associatedtype View: Decodable

    /// The game's folder under `web/`.
    static var folder: String { get }
    /// Where the state keeps its event log.
    static var log: WritableKeyPath<State, EventLog> { get }
    /// A sentence in `words.js` that is said once, as the table opens. Nil for none.
    static var firstWords: String? { get }
    /// The table before anything has happened.
    static func opening(_ config: Config) -> State
    static func fill(_ state: inout State, from view: View, viewer: Int) throws
    static func wire(_ action: Action) -> WireAction
    static func action(_ wire: WireAction) throws -> Action
    /// The kind of an event the game's JavaScript names its own way.
    static func kind(_ name: String) throws -> GameEvent.Kind
}

public extension SharedGame {
    static var firstWords: String? { nil }
    static func kind(_ name: String) throws -> GameEvent.Kind { try Wire.named(name) }
}

/// One table of a game run by the shared rules (`web/<game>/js`). It decides nothing. It passes
/// actions to the rules and, after each one, fills in `state` from what the viewer's seat may see,
/// so the screen can't come to depend on anything an online table wouldn't send.
///
/// Make a new one for each game. Once `apply` answers with a fault, or anything here throws, the
/// table is finished: make another.
public final class SharedTable<Game: SharedGame> {
    /// The table as the viewer sees it. Everybody else's hand is empty.
    public private(set) var state: Game.State
    public private(set) var seatToAct: Int?
    public private(set) var canDeal = false
    /// The status line for the viewer.
    public private(set) var status = ""

    let rules: SharedRules
    private let viewer: Int
    private var heard = -1
    private var legal = Legal(cards: [], refusals: [:], bids: [])

    /// - Parameters:
    ///   - scripts: a folder laid out as `web/` is.
    ///   - random: for tests that need particular cards. Left out, the system's generator is used.
    public init(config: Game.Config, scripts: URL, viewer: Int = 0, random: (() -> Double)? = nil) throws {
        self.viewer = viewer
        state = Game.opening(config)
        rules = try SharedRules(game: Game.folder, scripts: scripts, random: random)
        try rules.create(config: Wire.write(config))
        try refresh()
        if let words = Game.firstWords {
            state[keyPath: Game.log].add(.info, try say(words), seat: viewer, audience: viewer)
        }
    }

    public func apply(seat: Int, _ action: Game.Action) -> ActionResult {
        do {
            let answer: Answer = try Wire.read(rules.apply(seat: seat, action: Wire.write(Game.wire(action))))
            if answer.fatal == true { return .faulted(answer.reason ?? "the game cannot continue") }
            guard answer.ok else { return .refused(answer.reason ?? "that was refused") }
            try refresh()
            return .ok
        } catch {
            return .faulted("\(error)")
        }
    }

    /// The computer's move for a seat, or nil when it has nothing to decide.
    public func decide(seat: Int) throws -> Game.Action? {
        let wire: WireAction? = try Wire.read(rules.decide(seat: seat))
        return try wire.map { try Game.action($0) }
    }

    /// Why the viewer can't play a card they hold, in the rule's words. Nil when they can.
    public func whyNot(_ card: Card) -> String? {
        legal.cards.contains(card.id) ? nil : legal.refusals[card.id] ?? "not your turn"
    }

    /// The bids the viewer may make now, where the game has numbered bids.
    public var legalBids: [Int] { legal.bids }

    /// A review sentence for the viewer, by its name in `words.js`.
    public func say(_ which: String) throws -> String { try rules.say(which, seat: viewer) }

    /// Changes some of the settings. The game decides when each takes effect.
    public func configure<Changes: Encodable>(_ changes: Changes) throws { try rules.configure(Wire.write(changes)) }

    private func refresh() throws {
        var s = state
        try Game.fill(&s, from: Wire.read(rules.view(seat: viewer)), viewer: viewer)
        let news: Heard = try Wire.read(rules.events(seat: viewer, since: heard))
        for e in news.events {
            let kind = try Game.kind(e.kind)
            // A "you" line was written for this seat alone.
            s[keyPath: Game.log].add(kind, e.text, seat: e.seat ?? e.player, cards: try e.card.map { [try Wire.card($0)] } ?? [],
                                     audience: kind == .you ? viewer : nil)
        }
        let acting = try rules.seatToAct()
        let deals = try rules.canDeal()
        let moves: Legal = try Wire.read(rules.legal(seat: viewer))
        let line = try rules.say("status", seat: viewer)

        // Kept together, once all of it has been read.
        state = s
        heard = news.next
        seatToAct = Wire.seat(acting)
        canDeal = deals
        legal = moves
        status = line
    }
}

// MARK: - the JSON, as view.js and host.js write it

private struct Answer: Decodable {
    let ok: Bool
    let reason: String?
    let fatal: Bool?
}

private struct Legal: Decodable {
    let cards: Set<String>
    let refusals: [String: String]
    let bids: [Int]
}

private struct Heard: Decodable {
    struct Event: Decodable {
        let kind: String
        let text: String
        /// Some games call the seat "seat" and some "player".
        let seat: Int?
        let player: Int?
        let card: String?
    }
    let events: [Event]
    let next: Int
}

/// Any game's action.
public struct WireAction: Codable {
    let type: String
    var card: String?
    var cards: [String]?
    var bid: Int?
    var suit: String?
    var alone: Bool?
}

/// A card that can't be seen has no id.
struct WireCard: Decodable {
    let id: String?
    func card() throws -> Card { try Wire.card(id ?? "") }
}

struct WirePlay: Decodable {
    let seat: Int
    let card: WireCard
}

enum Wire {
    static func card(_ id: String) throws -> Card {
        guard let card = Card(id: id) else { throw SharedRules.Problem.script("there is no card \"\(id)\"") }
        return card
    }

    static func named<T: RawRepresentable>(_ name: String) throws -> T where T.RawValue == String {
        guard let value = T(rawValue: name) else { throw SharedRules.Problem.script("\(T.self) has no \"\(name)\"") }
        return value
    }

    /// The JavaScript says -1 for nobody.
    static func seat(_ n: Int) -> Int? { n < 0 ? nil : n }

    static func occupant(_ name: String) -> Occupant { name == "human" ? .human : .bot }

    static func read<T: Decodable>(_ json: String) throws -> T {
        try JSONDecoder().decode(T.self, from: Data(json.utf8))
    }

    static func write<T: Encodable>(_ value: T) throws -> String {
        String(decoding: try JSONEncoder().encode(value), as: UTF8.self)
    }
}
