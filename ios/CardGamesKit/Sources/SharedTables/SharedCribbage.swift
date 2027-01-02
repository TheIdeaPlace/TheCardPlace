import CardCore
import CribbageEngine
import SharedRules

public typealias SharedCribbageTable = SharedTable<SharedCribbage>

/// Cribbage on the shared rules, `web/cribbage-multiplayer/js`.
///
/// A few things in the state are left empty because no screen shows them: the undealt cards, the
/// deal, and the cards of earlier hands. So are the cards this seat may not see: the other hand
/// until the count, what the other seat threw, and the crib until it is counted.
public enum SharedCribbage: SharedGame {
    /// What a new game keeps from the one before it. The deal is always cut for.
    public struct Match: Encodable {
        let gamesWon: [Int]
        let gameNumber: Int

        /// - Parameters:
        ///   - gamesWon: for each player.
        ///   - gameNumber: the number the new game has.
        public init(gamesWon: [Int], gameNumber: Int) {
            self.gamesWon = gamesWon
            self.gameNumber = gameNumber
        }
    }

    public struct Config: Encodable {
        let rules: CribbageConfig
        let match: Match?

        public init(_ rules: CribbageConfig, match: Match? = nil) {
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

    /// The settings that can change at a table: the computer's skill from its next move on, and the
    /// target from the next game.
    public struct Changes: Encodable {
        let difficulty: Difficulty
        let targetScore: Int

        public init(difficulty: Difficulty, targetScore: Int) {
            self.difficulty = difficulty
            self.targetScore = targetScore
        }
    }

    public static let folder = "cribbage-multiplayer"
    public static var log: WritableKeyPath<CribbageState, EventLog> { \.log }
    public static func opening(_ config: Config) -> CribbageState { CribbageGame.createGame(config.rules) }

    public static func kind(_ name: String) throws -> GameEvent.Kind {
        switch name {
        // The cut for deal and the starter.
        case "cut": return .deal
        // Told to one seat: its cards, and what it threw.
        case "hand": return .you
        case "result": return .game
        // The accounting check found something wrong.
        case "error": return .info
        default: return try Wire.named(name)
        }
    }

    public static func wire(_ action: CribbageAction) -> WireAction {
        switch action {
        case .start: return WireAction(type: "start")
        case .cut: return WireAction(type: "cut")
        case .discard(let cards): return WireAction(type: "discard", cards: cards.map(\.id))
        case .play(let card): return WireAction(type: "play", card: card.id)
        case .go: return WireAction(type: "go")
        case .next: return WireAction(type: "next")
        case .nextHand: return WireAction(type: "nextHand")
        // The shared rules have no such action: a new game from the cut is a new table.
        case .newGame: return WireAction(type: "newGame")
        }
    }

    public static func action(_ wire: WireAction) throws -> CribbageAction {
        switch wire.type {
        case "cut": return .cut
        case "discard": return .discard(try (wire.cards ?? []).map(Wire.card))
        case "play": return .play(try Wire.card(wire.card ?? ""))
        case "go": return .go
        case "next": return .next
        default: throw SharedRules.Problem.script("the computer chose \"\(wire.type)\"")
        }
    }

    public static func fill(_ s: inout CribbageState, from v: View, viewer: Int) throws {
        s.phase = try Wire.named(v.phase)
        s.players = try v.players.map { p in
            CribbagePlayer(index: p.index, name: p.name, occupant: Wire.occupant(p.occupant),
                           hand: try seen(p.hand), kept: try seen(p.kept), played: try seen(p.played), score: p.score)
        }
        // What this game is played to, which the setting may no longer be.
        s.config.targetScore = v.target
        s.gamesWon = v.gamesWon
        s.gameNumber = v.gameNumber
        s.gameOver = v.gameOver
        s.gameWinner = Wire.seat(v.gameWinner)
        s.dealer = Wire.seat(v.dealer)
        s.handNumber = v.handNumber
        s.turn = v.turn
        s.cutForDeal = try v.cutForDeal.map { CribbageCut(cuts: try $0.cuts.map(Wire.card), tie: $0.tie) }
        s.crib = try seen(v.crib)
        // That a seat has thrown is seen by everybody. What it threw is not, so that is empty.
        s.discarded = try v.players.map { p in
            p.hasDiscarded ? try (v.discarded[p.index] ?? []).map(Wire.card) : nil
        }
        s.starter = try v.starter.map { try $0.card() }
        s.pile = try v.pile.map { CribbagePilePlay(player: $0.player, card: try $0.card.card()) }
        s.runStart = v.runStart
        s.count = v.count
        s.goSaid = v.goSaid
        s.lastPlayer = Wire.seat(v.lastPlayer)
        s.countStage = v.countStage
        s.countResults = try v.countResults.map { c in
            CribbageCountResult(who: c.who, kind: try Wire.named(c.kind),
                                result: ScoreBreakdown(items: try c.result.parts.map(item), total: c.result.total))
        }
        s.result = try v.result.map { r in
            CribbageHandResult(gameOver: r.gameOver, winner: r.winner, scores: r.scores, skunk: try r.skunk.map(skunk),
                               counts: s.countResults)
        }
        keep(&s, handsPlayed: v.handsPlayed)
    }

    /// The view says how many hands are finished but not what was in them, so that it stays small
    /// enough to send after every move. Each is kept here as it ends.
    private static func keep(_ s: inout CribbageState, handsPlayed: Int) {
        guard let result = s.result, s.history.count < handsPlayed else { return }
        s.history.append(CribbageHandRecord(
            // The deal has already passed to the other player.
            handNumber: s.handNumber, gameNumber: s.gameNumber, dealer: CribbageGame.other(s.dealer ?? 0),
            starter: s.starter, dealt: nil, discarded: [], kept: [], crib: [], pile: [],
            counts: result.counts, scores: result.scores, result: result))
    }

    private static func seen(_ cards: [WireCard]) throws -> [Card] {
        try cards.filter { $0.id != nil }.map { try $0.card() }
    }

    private static func item(_ part: View.Part) throws -> ScoreItem {
        ScoreItem(kind: part.kind == "fifteens" ? .fifteen : try Wire.named(part.kind), label: part.text,
                  points: part.points, count: part.count ?? 1)
    }

    private static func skunk(_ words: String) throws -> CribbageSkunk {
        switch words {
        case CribbageSkunk.skunk.words: return .skunk
        case CribbageSkunk.doubleSkunk.words: return .doubleSkunk
        default: throw SharedRules.Problem.script("there is no \"\(words)\"")
        }
    }

    public struct View: Decodable {
        struct Player: Decodable {
            let index: Int
            let name: String
            let occupant: String
            let score: Int
            let played: [WireCard]
            let hand: [WireCard]
            let kept: [WireCard]
            let hasDiscarded: Bool
        }
        struct Play: Decodable {
            let player: Int
            let card: WireCard
        }
        struct Cut: Decodable {
            let cuts: [String]
            let tie: Bool
        }
        /// One way a hand scores. Only some kinds are counted.
        struct Part: Decodable {
            let kind: String
            let points: Int
            let count: Int?
            let text: String
        }
        struct Count: Decodable {
            struct Result: Decodable {
                let total: Int
                let parts: [Part]
            }
            let who: Int
            let kind: String
            let result: Result
        }
        struct Result: Decodable {
            let gameOver: Bool
            let winner: Int?
            let scores: [Int]
            let skunk: String?
        }
        let phase: String
        let players: [Player]
        let target: Int
        let gamesWon: [Int]
        let gameNumber: Int
        let gameOver: Bool
        let gameWinner: Int
        let turn: Int
        let dealer: Int
        let handNumber: Int
        let cutForDeal: Cut?
        let starter: WireCard?
        let pile: [Play]
        let runStart: Int
        let count: Int
        let goSaid: [Bool]
        let lastPlayer: Int
        let countStage: Int
        let countResults: [Count]
        let crib: [WireCard]
        let discarded: [[String]?]
        let handsPlayed: Int
        let result: Result?
    }
}
