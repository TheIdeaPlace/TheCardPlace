import CardCore
import SharedRules
import SheepheadEngine

public typealias SharedSheepheadTable = SharedTable<SharedSheephead>

/// Sheephead on the shared rules, `web/sheephead-multiplayer/js`.
///
/// The state holds what this seat may know: the sides once they are public, or once its own hand
/// gives them away, and what was buried for the picker alone. Everybody else's cards and the blind
/// are left empty. The deal is there once the hand is over.
public enum SharedSheephead: SharedGame {
    public struct Config: Encodable {
        /// With the number of seats settled and every seat named.
        let rules: SheepheadConfig

        public init(_ rules: SheepheadConfig) { self.rules = SheepheadGame.createGame(rules).config }

        private enum Key: String, CodingKey {
            case names, numPlayers, allPass, blackQueenDoubler, redQueenDoubler, redealDoubler, difficulty
        }

        public func encode(to encoder: Encoder) throws {
            var c = encoder.container(keyedBy: Key.self)
            try c.encode(rules.names, forKey: .names)
            try c.encode(rules.players, forKey: .numPlayers)
            try c.encode(rules.allPass, forKey: .allPass)
            try c.encode(rules.blackQueenDoubler, forKey: .blackQueenDoubler)
            try c.encode(rules.redQueenDoubler, forKey: .redQueenDoubler)
            try c.encode(rules.redealDoubler, forKey: .redealDoubler)
            try c.encode(rules.difficulty, forKey: .difficulty)
        }
    }

    /// The setting that can change at a table: the computer's skill, from its next move on.
    public struct Changes: Encodable {
        let difficulty: Difficulty
        public init(difficulty: Difficulty) { self.difficulty = difficulty }
    }

    public static let folder = "sheephead-multiplayer"
    public static var log: WritableKeyPath<SheepheadState, EventLog> { \.log }
    public static func opening(_ config: Config) -> SheepheadState { SheepheadGame.createGame(config.rules) }

    public static func kind(_ name: String) throws -> GameEvent.Kind {
        switch name {
        case "pass", "bury": return .pick
        // The accounting check found something wrong.
        case "error": return .info
        default: return try Wire.named(name)
        }
    }

    public static func wire(_ action: SheepheadAction) -> WireAction {
        switch action {
        case .start: return WireAction(type: "start")
        case .pick: return WireAction(type: "pick")
        case .pass: return WireAction(type: "pass")
        case .bury(let cards): return WireAction(type: "bury", cards: cards.map(\.id))
        case .play(let card): return WireAction(type: "play", card: card.id)
        case .nextHand: return WireAction(type: "nextHand")
        // The shared rules have no such action: a new game is a new table.
        case .newGame: return WireAction(type: "newGame")
        }
    }

    public static func action(_ wire: WireAction) throws -> SheepheadAction {
        switch wire.type {
        case "pick": return .pick
        case "pass": return .pass
        case "bury": return .bury(try (wire.cards ?? []).map(Wire.card))
        case "play": return .play(try Wire.card(wire.card ?? ""))
        default: throw SharedRules.Problem.script("the computer chose \"\(wire.type)\"")
        }
    }

    public static func fill(_ s: inout SheepheadState, from v: View, viewer: Int) throws {
        s.phase = try Wire.named(v.phase)
        s.players = try v.players.map { p in
            SheepheadPlayer(index: p.index, name: p.name, occupant: Wire.occupant(p.occupant), hand: try seen(p.hand),
                            tricksWon: p.tricksWon, points: p.points, score: p.score)
        }
        s.dealer = Wire.seat(v.dealer)
        s.handNumber = v.handNumber
        s.turn = v.turn
        s.leader = v.leader
        s.passCount = v.passCount
        s.isLeaster = v.isLeaster
        s.picker = Wire.seat(v.picker)
        s.partnerRevealed = v.partnerRevealed
        // Left out of the view until this seat may know them.
        s.alone = v.alone ?? false
        if let partner = v.partner { s.partner = Wire.seat(partner) } else { s.partner = secretPartner(s, viewer: viewer) }
        s.pickedUp = try v.pickedUp.map(Wire.card)
        s.buried = try seen(v.buried)
        s.trick = try v.trick.map { SheepheadPlay(player: $0.player, card: try $0.card.card()) }
        s.played = try seen(v.played)
        s.trickLog = try v.trickLog.map { t in
            SheepheadTrick(plays: try t.plays.map { SheepheadPlay(player: $0.player, card: try Wire.card($0.card)) },
                           winner: t.winner, points: t.points, fromBlind: t.fromBlind)
        }
        s.lastTrick = s.trickLog.last
        s.pickLog = v.pickLog.map { SheepheadPickEntry(player: $0.player, picked: $0.action == "pick") }
        s.revealInfo = v.revealInfo.map { SheepheadReveal(trick: $0.trick, player: $0.player, alone: $0.alone) }
        s.doublers = try v.doublers.map { d in
            SheepheadDoubler(kind: try Wire.named(d.kind), player: Wire.seat(d.player), text: d.text)
        }
        s.redealDoubler = v.redealDoubler
        s.nextHandDoubler = v.nextHandDoubler
        s.dealt = try v.dealt.map { d in
            SheepheadDeal(hands: try d.hands.map { try $0.map(Wire.card) }, blind: try d.blind.map(Wire.card))
        }
        s.result = v.result.map { r in
            SheepheadResult(leaster: r.leaster, pickerPoints: r.pickerPts ?? 0, opponentPoints: r.oppPts ?? 0,
                            buriedPoints: r.buriedPts ?? 0, pickerWins: r.pickerWins ?? false, multiplier: r.mult ?? 1, factor: r.factor, label: r.label,
                            deltas: r.deltas, winners: r.winners, summary: r.summary)
        }
        keep(&s, from: v)
    }

    /// The viewer, when the jack of diamonds in their own hand makes them the partner.
    private static func secretPartner(_ s: SheepheadState, viewer: Int) -> Int? {
        guard s.phase == .play, let picker = s.picker, picker != viewer, s.spec.partner,
              s.players[viewer].hand.contains(SheepheadGame.partnerCard) else { return nil }
        return viewer
    }

    /// The view says how many hands are finished but not what was in them, so that it stays small
    /// enough to send after every move. Each is kept here as it ends.
    private static func keep(_ s: inout SheepheadState, from v: View) {
        guard let result = s.result, let dealt = s.dealt, s.history.count < v.handsPlayed else { return }
        let failedBefore = s.history.filter { !$0.problems.isEmpty }.count
        s.history.append(SheepheadHandRecord(
            handNumber: s.handNumber, dealer: s.dealer ?? 0, names: s.players.map(\.name), dealt: dealt,
            pickLog: s.pickLog, picker: s.picker, partner: s.partner, alone: s.alone, isLeaster: s.isLeaster,
            buried: s.buried, buriedPoints: result.buriedPoints, blindLeft: [], reveal: s.revealInfo, tricks: s.trickLog,
            points: s.players.map(\.points), tricksWon: s.players.map(\.tricksWon), result: result,
            scoresAfter: s.players.map(\.score),
            // What was wrong is in the log.
            problems: v.handsFailingAudit > failedBefore ? ["The hand does not add up."] : []))
    }

    private static func seen(_ cards: [WireCard]) throws -> [Card] {
        try cards.filter { $0.id != nil }.map { try $0.card() }
    }

    public struct View: Decodable {
        struct Player: Decodable {
            let index: Int
            let name: String
            let occupant: String
            let tricksWon: Int
            let points: Int
            let score: Int
            let hand: [WireCard]
        }
        struct Play: Decodable {
            let player: Int
            let card: WireCard
        }
        struct Trick: Decodable {
            struct Play: Decodable {
                let player: Int
                let card: String
            }
            let plays: [Play]
            let winner: Int
            let points: Int
            let fromBlind: Int
        }
        struct Pick: Decodable {
            let player: Int
            let action: String
        }
        struct Reveal: Decodable {
            let trick: Int
            let player: Int
            let alone: Bool
        }
        struct Doubler: Decodable {
            let kind: String
            let player: Int
            let text: String
        }
        struct Deal: Decodable {
            let hands: [[String]]
            let blind: [String]
        }
        struct Result: Decodable {
            let leaster: Bool
            let label: String
            let winners: [Int]
            // A leaster has no picker, so it has none of these.
            let pickerPts: Int?
            let oppPts: Int?
            let buriedPts: Int?
            let pickerWins: Bool?
            let mult: Int?
            let factor: Int
            let deltas: [Int]
            let summary: String
        }
        let phase: String
        let players: [Player]
        let turn: Int
        let leader: Int
        let dealer: Int
        let handNumber: Int
        let passCount: Int
        let isLeaster: Bool
        let picker: Int
        let partnerRevealed: Bool
        let alone: Bool?
        let partner: Int?
        let pickedUp: [String]
        let buried: [WireCard]
        let trick: [Play]
        let played: [WireCard]
        let trickLog: [Trick]
        let pickLog: [Pick]
        let revealInfo: Reveal?
        let doublers: [Doubler]
        let redealDoubler: Bool
        let nextHandDoubler: Bool
        let dealt: Deal?
        let result: Result?
        let handsPlayed: Int
        let handsFailingAudit: Int
    }
}
