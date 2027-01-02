import CardCore
import HeartsEngine
import SharedRules

public typealias SharedHeartsTable = SharedTable<SharedHearts>

/// Hearts on the shared rules, `web/hearts/js`.
public enum SharedHearts: SharedGame {
    public static let folder = "hearts"
    public static var log: WritableKeyPath<HeartsState, EventLog> { \.log }
    public static func opening(_ config: HeartsConfig) -> HeartsState { HeartsGame.createGame(config) }

    public static func wire(_ action: HeartsAction) -> WireAction {
        switch action {
        case .start: return WireAction(type: "start")
        case .pass(let chosen): return WireAction(type: "pass", cards: chosen.ids)
        case .play(let card): return WireAction(type: "play", card: card.id)
        case .nextHand: return WireAction(type: "nextHand")
        // The shared rules have no such action: a new game is a new table.
        case .newGame: return WireAction(type: "newGame")
        }
    }

    public static func action(_ wire: WireAction) throws -> HeartsAction {
        if wire.type == "pass", let cards = wire.cards { return .pass(try cards.map(Wire.card)) }
        if wire.type == "play", let card = wire.card { return .play(try Wire.card(card)) }
        throw SharedRules.Problem.script("the computer chose \"\(wire.type)\"")
    }

    /// A pass shows only that it was made.
    public static func fill(_ s: inout HeartsState, from v: View, viewer: Int) throws {
        s.phase = try Wire.named(v.phase)
        s.players = try v.players.map { p in
            HeartsPlayer(index: p.index, name: p.name, occupant: Wire.occupant(p.occupant),
                         hand: try p.index == viewer ? p.hand.map { try $0.card() } : [],
                         taken: try p.taken.map { try $0.card() }, score: p.score, handPoints: p.handPoints)
        }
        s.dealNumber = v.dealNumber
        s.passDirection = try Wire.named(v.passDir)
        s.passing = v.passedIn.map { $0 ? [] : nil }
        s.received = try v.players.map { try $0.index == viewer ? v.received?.map { try $0.card() } : nil }
        s.turn = v.turn
        s.leader = v.leader
        s.trick = try plays(v.trick)
        s.tricksPlayed = v.tricksPlayed
        s.heartsBroken = v.heartsBroken
        s.lastTrick = try v.lastTrick.map {
            HeartsLastTrick(cards: try plays($0.cards), winner: $0.winner, points: $0.points)
        }
        s.history = try v.history.map {
            HeartsHandRecord(deal: $0.deal, passDirection: try Wire.named($0.passDir), points: $0.points,
                             shooter: Wire.seat($0.shooter), scores: $0.scores)
        }
        s.winner = Wire.seat(v.winner)
    }

    private static func plays(_ trick: [WirePlay]) throws -> [HeartsTrickPlay] {
        try trick.map { HeartsTrickPlay(seat: $0.seat, card: try $0.card.card()) }
    }

    public struct View: Decodable {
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
}
