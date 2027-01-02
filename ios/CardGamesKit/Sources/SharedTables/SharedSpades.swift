import CardCore
import SharedRules
import SpadesEngine

public typealias SharedSpadesTable = SharedTable<SharedSpades>

/// Spades on the shared rules, `web/spades/js`.
public enum SharedSpades: SharedGame {
    public static let folder = "spades"
    public static var log: WritableKeyPath<SpadesState, EventLog> { \.log }
    public static func opening(_ config: SpadesConfig) -> SpadesState { SpadesGame.createGame(config) }

    /// News of a nil is heard with the bids, and a bag penalty with the scores.
    public static func kind(_ name: String) throws -> GameEvent.Kind {
        switch name {
        case "nil": return .bid
        case "bags": return .score
        default: return try Wire.named(name)
        }
    }

    public static func wire(_ action: SpadesAction) -> WireAction {
        switch action {
        case .start: return WireAction(type: "start")
        case .bid(let tricks): return WireAction(type: "bid", bid: tricks)
        case .play(let card): return WireAction(type: "play", card: card.id)
        case .nextHand: return WireAction(type: "nextHand")
        // The shared rules have no such action: a new game is a new table.
        case .newGame: return WireAction(type: "newGame")
        }
    }

    public static func action(_ wire: WireAction) throws -> SpadesAction {
        if wire.type == "bid", let tricks = wire.bid { return .bid(tricks) }
        if wire.type == "play", let card = wire.card { return .play(try Wire.card(card)) }
        throw SharedRules.Problem.script("the computer chose \"\(wire.type)\"")
    }

    public static func fill(_ s: inout SpadesState, from v: View, viewer: Int) throws {
        s.phase = try Wire.named(v.phase)
        s.players = try v.players.map { p in
            SpadesPlayer(index: p.index, name: p.name, occupant: Wire.occupant(p.occupant),
                         hand: try p.index == viewer ? p.hand.map { try $0.card() } : [],
                         bid: p.bid, tricks: p.tricks)
        }
        s.dealer = Wire.seat(v.dealer)
        s.dealNumber = v.dealNumber
        s.turn = v.turn
        s.leader = v.leader
        s.trick = try plays(v.trick)
        s.tricksPlayed = v.tricksPlayed
        s.spadesBroken = v.spadesBroken
        s.lastTrick = try v.lastTrick.map { SpadesCompletedTrick(cards: try plays($0.cards), winner: $0.winner) }
        s.playedThisHand = try v.played.map { try $0.card() }
        s.scores = v.scores
        s.bags = v.bags
        s.history = v.history
        s.winner = Wire.seat(v.winner)
    }

    private static func plays(_ trick: [WirePlay]) throws -> [SpadesPlay] {
        try trick.map { SpadesPlay(seat: $0.seat, card: try $0.card.card()) }
    }

    public struct View: Decodable {
        struct Player: Decodable {
            let index: Int
            let name: String
            let occupant: String
            let bid: Int?
            let tricks: Int
            let hand: [WireCard]
        }
        struct Trick: Decodable {
            let cards: [WirePlay]
            let winner: Int
        }
        let phase: String
        let players: [Player]
        let turn: Int
        let leader: Int
        let dealer: Int
        let dealNumber: Int
        let trick: [WirePlay]
        let tricksPlayed: Int
        let spadesBroken: Bool
        let lastTrick: Trick?
        let played: [WireCard]
        let scores: [Int]
        let bags: [Int]
        let history: [SpadesHandRecord]
        let winner: Int
    }
}
