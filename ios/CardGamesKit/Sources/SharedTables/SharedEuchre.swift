import CardCore
import EuchreEngine
import SharedRules

public typealias SharedEuchreTable = SharedTable<SharedEuchre>

/// Euchre on the shared rules, `web/euchre/js`.
///
/// A few things in the state are left empty because no screen shows them: the bidding so far, the
/// cards of earlier hands, and the one-line summary of a hand, which is in the log.
public enum SharedEuchre: SharedGame {
    /// What a new game keeps from the one before it.
    public struct Match: Encodable {
        let gamesWon: [Int]
        let gameNumber: Int
        let dealer: Int

        /// - Parameters:
        ///   - gamesWon: for each side.
        ///   - gameNumber: the number the new game has.
        ///   - dealer: who dealt last, so the deal moves on. Nil to draw the dealer again.
        public init(gamesWon: [Int], gameNumber: Int, dealer: Int?) {
            self.gamesWon = gamesWon
            self.gameNumber = gameNumber
            self.dealer = dealer ?? -1
        }
    }

    public struct Config: Encodable {
        let rules: EuchreConfig
        let match: Match?

        public init(_ rules: EuchreConfig, match: Match? = nil) {
            self.rules = rules
            self.match = match
        }

        private enum Key: String, CodingKey { case match }

        /// The settings, with the match beside them.
        public func encode(to encoder: Encoder) throws {
            try rules.encode(to: encoder)
            var more = encoder.container(keyedBy: Key.self)
            try more.encodeIfPresent(match, forKey: .match)
        }
    }

    public static let folder = "euchre"
    public static let firstWords: String? = "opening"
    public static var log: WritableKeyPath<EuchreState, EventLog> { \.log }
    public static func opening(_ config: Config) -> EuchreState { EuchreState(players: [], config: config.rules) }

    public static func kind(_ name: String) throws -> GameEvent.Kind {
        switch name {
        // Told to one seat: its cards, what it took and what it put back.
        case "hand": return .you
        case "result": return .hand
        default: return try Wire.named(name)
        }
    }

    public static func wire(_ action: EuchreAction) -> WireAction {
        switch action {
        case .start: return WireAction(type: "start")
        case .orderUp(let alone): return WireAction(type: "order", alone: alone)
        case .pass: return WireAction(type: "pass")
        case .callSuit(let suit, let alone): return WireAction(type: "call", suit: suit.rawValue, alone: alone)
        case .discard(let card): return WireAction(type: "discard", card: card.id)
        case .play(let card): return WireAction(type: "play", card: card.id)
        case .nextHand: return WireAction(type: "nextHand")
        // The shared rules have no such action: a new game is a new table.
        case .newGame: return WireAction(type: "newGame")
        }
    }

    public static func action(_ wire: WireAction) throws -> EuchreAction {
        switch wire.type {
        case "order": return .orderUp(alone: wire.alone ?? false)
        case "pass": return .pass
        case "call": return .callSuit(try Wire.named(wire.suit ?? ""), alone: wire.alone ?? false)
        case "discard": return .discard(try Wire.card(wire.card ?? ""))
        case "play": return .play(try Wire.card(wire.card ?? ""))
        default: throw SharedRules.Problem.script("the computer chose \"\(wire.type)\"")
        }
    }

    public static func fill(_ s: inout EuchreState, from v: View, viewer: Int) throws {
        // The JavaScript stays at handOver when somebody has won, and says so beside it.
        s.phase = v.gameOver ? .gameOver : try Wire.named(v.phase)
        s.players = try v.players.map { p in
            EuchrePlayer(index: p.index, name: p.name, occupant: Wire.occupant(p.occupant),
                         hand: try p.index == viewer ? p.hand.map { try $0.card() } : [],
                         tricksWon: p.tricksWon)
        }
        s.scores = v.scores
        s.gamesWon = v.gamesWon
        s.gameNumber = v.gameNumber
        s.gameWinner = Wire.seat(v.gameWinner)
        s.dealer = Wire.seat(v.dealer)
        s.handNumber = v.handNumber
        s.turn = v.turn
        s.leader = v.leader
        s.trump = try suit(v.trump)
        s.maker = Wire.seat(v.maker)
        s.alone = v.alone
        s.sittingOut = Wire.seat(v.sittingOut)
        s.upcard = try v.upcard.map { try $0.card() }
        s.upcardStatus = try Wire.named(v.upcardStatus)
        s.deniedSuit = try suit(v.deniedSuit)
        s.kitty = try v.kitty.map { try $0.card() }
        s.discard = try v.discard.map { try $0.card() }
        s.trick = try plays(v.trick)
        s.lastTrick = try v.lastTrick.map { EuchreTrick(number: $0.number, plays: try plays($0.plays), winner: $0.winner) }
        s.played = try v.played.map { try $0.card() }
        s.trickLog = try v.trickLog.map { t in
            EuchreTrick(number: t.number, plays: try t.plays.map { EuchrePlay(player: $0.player, card: try Wire.card($0.card)) },
                        winner: t.winner)
        }
        s.dealt = try v.dealt.map { d in
            EuchreDeal(hands: try d.hands.map { try $0.map(Wire.card) }, upcard: try Wire.card(d.upcard),
                       kitty: try d.kitty.map(Wire.card))
        }
        s.result = try v.result.map { r in
            EuchreResult(thrownIn: r.thrownIn ?? false, makerTeam: r.makerTeam, made: r.made ?? 0, euchred: r.euchred ?? false,
                         alone: r.alone ?? false, trump: try suit(r.trump), maker: r.maker, deltas: r.deltas, label: r.label,
                         scores: v.scores, gameOver: v.gameOver, gameWinner: Wire.seat(v.gameWinner))
        }
        keep(&s, handsPlayed: v.handsPlayed)
    }

    /// The view says how many hands are finished but not what was in them, so that it stays small
    /// enough to send after every move. Each is kept here as it ends.
    private static func keep(_ s: inout EuchreState, handsPlayed: Int) {
        guard let result = s.result, s.history.count < handsPlayed else { return }
        s.history.append(EuchreHandRecord(
            handNumber: s.handNumber, gameNumber: s.gameNumber, dealer: s.dealer ?? 0, trump: s.trump, maker: s.maker,
            alone: s.alone, sittingOut: s.sittingOut, upcard: s.upcard, turnedDown: s.upcardStatus == .turnedDown,
            discard: s.discard, kitty: [], dealt: [], tricks: [], tricksWon: s.players.map(\.tricksWon),
            result: result, scores: s.scores, problems: []))
    }

    private static func suit(_ letter: String?) throws -> Suit? { try letter.map { try Wire.named($0) } }

    private static func plays(_ trick: [View.Play]) throws -> [EuchrePlay] {
        try trick.map { EuchrePlay(player: $0.player, card: try $0.card.card()) }
    }

    public struct View: Decodable {
        struct Player: Decodable {
            let index: Int
            let name: String
            let occupant: String
            let tricksWon: Int
            let hand: [WireCard]
        }
        struct Play: Decodable {
            let player: Int
            let card: WireCard
        }
        struct Trick: Decodable {
            let number: Int
            let plays: [Play]
            let winner: Int
        }
        struct LoggedTrick: Decodable {
            struct Play: Decodable {
                let player: Int
                let card: String
            }
            let number: Int
            let plays: [Play]
            let winner: Int
        }
        struct Deal: Decodable {
            let hands: [[String]]
            let upcard: String
            let kitty: [String]
        }
        /// A hand that was thrown in has only the first three.
        struct Result: Decodable {
            let thrownIn: Bool?
            let deltas: [Int]
            let label: String
            let makerTeam: Int?
            let made: Int?
            let euchred: Bool?
            let alone: Bool?
            let trump: String?
            let maker: Int?
        }
        let phase: String
        let gameOver: Bool
        let gameWinner: Int
        let players: [Player]
        let scores: [Int]
        let gamesWon: [Int]
        let gameNumber: Int
        let turn: Int
        let leader: Int
        let dealer: Int
        let handNumber: Int
        let trump: String?
        let maker: Int
        let alone: Bool
        let sittingOut: Int
        let deniedSuit: String?
        let upcard: WireCard?
        let upcardStatus: String
        let trick: [Play]
        let played: [WireCard]
        let trickLog: [LoggedTrick]
        let lastTrick: Trick?
        let kitty: [WireCard]
        let discard: WireCard?
        let dealt: Deal?
        let result: Result?
        let handsPlayed: Int
    }
}
