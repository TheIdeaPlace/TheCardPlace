import CardCore
import CribbageEngine
import XCTest
@testable import SharedRules
@testable import SharedTables

/// The shared rules against the Swift ones they replace: the same cards, the same moves, and every
/// line, review sentence, refusal and computer choice compared. Goes when the Swift rules go.
final class SharedCribbageTests: XCTestCase {
    private enum Style { case computer, anyLegal, oneBad }

    private struct Seen {
        var tie = false, skunk = false, heels = false, go = false, thirtyOne = false, tooBig = false
        var wonInThePlay = false, wonInTheCount = false
    }

    /// Both seats, every skill and both targets: with the computer's choices, then with any legal
    /// card, then with one player who throws and plays as badly as possible, to be skunked. Each
    /// table plays two games, the second to the other target.
    func testWholeGamesMatchTheOldEngine() throws {
        var seen = Seen()
        var seed: UInt64 = 0
        for target in CribbageConfig.targets {
            for viewer in 0..<2 {
                let tables: [(Difficulty, Style)] = [(.easy, .computer), (.normal, .computer), (.hard, .computer),
                                                     (.normal, .anyLegal), (.hard, .oneBad)]
                for (skill, style) in tables {
                    seed += 1
                    // "You" takes different verbs from a name.
                    let config = CribbageConfig(names: seed % 3 == 0 ? ["You", "Ruth"] : ["Ann", "Bo"],
                                                difficulty: skill, targetScore: target)
                    try playBoth(config, seed: seed, viewer: viewer, style: style, seen: &seen)
                }
            }
        }
        XCTAssert(seen.tie, "no cut was tied, so that sentence was not compared")
        XCTAssert(seen.skunk, "nobody was skunked, so that sentence was not compared")
        XCTAssert(seen.heels, "no jack was turned up, so that line was not compared")
        XCTAssert(seen.go, "the viewer never had to say go, so those sentences were not compared")
        XCTAssert(seen.thirtyOne, "the count never reached thirty-one, so that line was not compared")
        XCTAssert(seen.tooBig, "no card was ever too big to play, so that refusal was not compared")
        XCTAssert(seen.wonInThePlay, "no game was won during the play")
        XCTAssert(seen.wonInTheCount, "no game was won during the count")
    }

    private func playBoth(_ config: CribbageConfig, seed: UInt64, viewer: Int, style: Style, seen: inout Seen) throws {
        let carries = seed % 2 == 0
        var old = CribbageGame.createGame(config)
        if carries {
            old.gamesWon = [2, 1]
            old.gameNumber = 4
        }
        var oldRng = RandomSource(seed: seed)
        var dice = RandomSource(seed: seed &+ 1000)
        let deal = Dealer(seed: seed)
        let match = carries ? SharedCribbage.Match(gamesWon: [2, 1], gameNumber: 4) : nil
        let now = try SharedCribbageTable(config: SharedCribbage.Config(config, match: match), scripts: web, viewer: viewer,
                                          random: deal.next)
        let game = "seed \(seed), seat \(viewer)"

        func both(_ seat: Int, _ action: CribbageAction) {
            let a = CribbageGame.applyAction(&old, seat: seat, action: action, rng: &oldRng)
            XCTAssertEqual(a, now.apply(seat: seat, action), "\(game): \(action)")
        }

        func compare() throws {
            XCTAssertEqual(old.log.events(for: viewer).map { "\($0.kind) \($0.text)" },
                           now.state.log.events(for: viewer).map { "\($0.kind) \($0.text)" }, game)
            XCTAssertEqual(CribbageReview.status(old, seat: viewer), now.status, game)
            XCTAssertEqual(CribbageReview.prompt(old, seat: viewer), try now.say("prompt"), game)
            XCTAssertEqual(CribbageReview.hand(old, seat: viewer), try now.say("hand"), game)
            XCTAssertEqual(CribbageReview.play(old, seat: viewer), try now.say("play"), game)
            XCTAssertEqual(CribbageReview.lastCount(old, seat: viewer), try now.say("lastCount"), game)
            XCTAssertEqual(CribbageReview.scores(old, seat: viewer), try now.say("scores"), game)
            XCTAssertEqual(CribbageReview.dealerAndCrib(old, seat: viewer), try now.say("crib"), game)
            XCTAssertEqual(CribbageReview.countingAid(old, seat: viewer), try now.say("cardsPlayed"), game)
            XCTAssertEqual(CribbageReview.playOrder(old, seat: viewer), try now.say("playOrder"), game)
            XCTAssertEqual(CribbageReview.handSummary(old, seat: viewer), try now.say("result"), game)
            XCTAssertEqual(CribbageReview.idleReason(old, seat: viewer), try now.say("idle"), game)

            XCTAssertEqual(CribbageGame.seatToAct(old), now.seatToAct, game)
            XCTAssertEqual(CribbageGame.canDeal(old), now.canDeal, game)
            if old.phase == .play, old.turn == viewer {
                for c in old.players[viewer].hand {
                    XCTAssertEqual(CribbageGame.whyNot(old, seat: viewer, card: c), now.whyNot(c), "\(game): \(c)")
                }
            }

            // What the screen draws, apart from what this seat may not see and what isn't kept.
            let over = old.phase == .roundOver || old.phase == .gameOver, other = CribbageGame.other(viewer)
            var drawn = old
            if !over {
                if old.phase != .count {
                    drawn.players[other].hand = []
                    drawn.players[other].kept = []
                }
                if old.discarded[other] != nil { drawn.discarded[other] = [] }
                if old.countStage < 3 { drawn.crib = [] }
            }
            drawn.deck = []
            drawn.dealt = nil
            drawn.config = now.state.config
            drawn.log = now.state.log
            drawn.history = now.state.history
            XCTAssertEqual(drawn, now.state, game)
            XCTAssertEqual(old.target, now.state.target, game)
            XCTAssertEqual(old.history.map(row), now.state.history.map(row), game)
        }

        try compare()
        both(0, .start)
        var moves = 0, games = 0
        while moves < 5000 {
            moves += 1
            try compare()
            look(old, viewer: viewer, seen: &seen)
            if old.phase == .gameOver {
                games += 1
                if games == 2 { break }
            }
            guard let seat = CribbageGame.seatToAct(old) else {
                // The new target is set between hands as well, and must wait for the next game.
                let next = config.targetScore == 121 ? 61 : 121
                try now.configure(SharedCribbage.Changes(difficulty: config.difficulty, targetScore: next))
                XCTAssertEqual(CribbageReview.scores(old, seat: viewer), try now.say("scores"), game)
                if old.phase == .gameOver { old.config.targetScore = next }
                both(0, .nextHand)
                continue
            }
            var luck = RandomSource(seed: UInt64(moves))
            var choice = try XCTUnwrap(CribbageAI.decide(old, seat: seat, rng: &luck))
            deal.choose(with: RandomSource(seed: UInt64(moves)), from: CribbageGame.legalPlays(old, seat: seat).count)
            XCTAssertEqual(choice, try now.decide(seat: seat), game)
            deal.choose(with: nil, from: 0)

            if dice.chance(0.25) {
                for (who, action) in refused(old, seat: seat, dice: &dice) { both(who, action) }
            }
            switch style {
            case .computer: break
            case .anyLegal: choice = any(old, seat: seat, dice: &dice) ?? choice
            case .oneBad: if seat == 0 { choice = worst(old, seat: seat) ?? choice }
            }
            both(seat, choice)
        }
        XCTAssertEqual(games, 2, game)
    }

    private func look(_ s: CribbageState, viewer: Int, seen: inout Seen) {
        seen.tie = seen.tie || s.cutForDeal?.tie == true
        seen.skunk = seen.skunk || s.result?.skunk != nil
        seen.heels = seen.heels || s.starter?.rank == .jack
        seen.thirtyOne = seen.thirtyOne || s.count == 31
            || s.log.events(for: viewer).contains { $0.text.contains("thirty-one for two") }
        if s.phase == .play, s.turn == viewer {
            let legal = CribbageGame.legalPlays(s, seat: viewer).count
            seen.go = seen.go || legal == 0
            seen.tooBig = seen.tooBig || legal < s.players[viewer].hand.count
        }
        guard s.phase == .gameOver else { return }
        if s.countResults.isEmpty { seen.wonInThePlay = true } else { seen.wonInTheCount = true }
    }

    /// Moves that must be refused, in the same words.
    private func refused(_ s: CribbageState, seat: Int, dice: inout RandomSource) -> [(Int, CribbageAction)] {
        let other = CribbageGame.other(seat), mine = s.players[seat].hand
        var out: [(Int, CribbageAction)] = [(seat, .start), (seat, .nextHand)]
        if s.phase != .cutForDeal { out.append((other, .cut)) }
        if s.phase == .discard {
            out.append((seat, .discard([mine[0]])))
            out.append((seat, .discard([mine[0], mine[0]])))
            out.append((seat, .discard([mine[0], s.deck[0]])))
            if s.hasDiscarded(other) { out.append((other, .discard(Array(s.players[other].hand.prefix(2))))) }
        } else {
            out.append((seat, .discard(Array(mine.prefix(2)))))
        }
        out.append((other, .go))
        out.append((other, .next))
        guard let first = mine.first else { return out }
        out.append((other, .play(first)))
        guard s.phase == .play else { return out }
        if !CribbageGame.legalPlays(s, seat: seat).isEmpty { out.append((seat, .go)) }
        let bad = mine.filter { CribbageGame.whyNot(s, seat: seat, card: $0) != nil }
        if !bad.isEmpty { out.append((seat, .play(bad[dice.nextInt(below: bad.count)]))) }
        if let gone = s.players[seat].played.first { out.append((seat, .play(gone))) }
        return out
    }

    /// Any throw or card at all, or nil where there is only one thing to do.
    private func any(_ s: CribbageState, seat: Int, dice: inout RandomSource) -> CribbageAction? {
        let from = s.phase == .discard ? s.players[seat].hand : CribbageGame.legalPlays(s, seat: seat)
        guard !from.isEmpty else { return nil }
        let first = dice.nextInt(below: from.count)
        guard s.phase == .discard else { return .play(from[first]) }
        return .discard([from[first], from[(first + 1 + dice.nextInt(below: from.count - 1)) % from.count]])
    }

    /// The throw that keeps least, or the card that scores least.
    private func worst(_ s: CribbageState, seat: Int) -> CribbageAction? {
        guard s.phase == .discard else {
            return CribbageGame.legalPlays(s, seat: seat)
                .min { CribbageGame.pointsForPlay(s, card: $0).total < CribbageGame.pointsForPlay(s, card: $1).total }
                .map { .play($0) }
        }
        let hand = s.players[seat].hand
        var least = Int.max
        var thrown: [Card] = []
        for a in hand {
            for b in hand where a != b {
                let worth = CribbageScoring.quickTotal(hand.filter { $0 != a && $0 != b }, starter: nil, isCrib: false)
                if worth < least {
                    least = worth
                    thrown = [a, b]
                }
            }
        }
        return .discard(thrown)
    }

    /// What the Hands played table shows, and what was counted.
    private func row(_ h: CribbageHandRecord) -> String {
        "\(h.handNumber) \(h.gameNumber) \(h.dealer) \(h.starter?.id ?? "") \(h.scores) "
            + (h.result?.counts ?? []).map { "\($0.who) \($0.kind) \($0.result.spoken)" }.joined(separator: "; ")
    }

    /// The computer's skill can change between hands.
    func testSkillCanBeChanged() throws {
        let table = try SharedCribbageTable(config: SharedCribbage.Config(CribbageConfig(difficulty: .hard)), scripts: web)
        try table.configure(SharedCribbage.Changes(difficulty: .easy, targetScore: 121))
        XCTAssert(try table.rules.save().contains("\"difficulty\":\"easy\""))
    }
}

/// Random numbers for the shared rules: a shuffle for each cut and each hand.
private final class Dealer {
    private let deal: SameDeal
    /// Where the numbers come from while the computer is choosing.
    private var choosing: RandomSource?
    private var legal = 0
    private var chance = true

    init(seed: UInt64) {
        deal = SameDeal(rng: RandomSource(seed: seed), pack: Card.fullDeck, suits: [.clubs, .spades, .hearts, .diamonds],
                        ranks: [.ace] + Rank.allCases.filter { $0 != .ace })
    }

    func choose(with rng: RandomSource?, from legal: Int) {
        choosing = rng
        self.legal = legal
        chance = true
    }

    /// The first number decides whether it plays any card it can, and the second which.
    func next() -> Double {
        guard choosing != nil else { return deal.next() }
        guard chance else { return (Double(choosing!.nextInt(below: legal)) + 0.5) / Double(legal) }
        chance = false
        return choosing!.nextUnit()
    }
}
