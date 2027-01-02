import CardCore
import SheepheadEngine
import XCTest
@testable import SharedRules
@testable import SharedTables

/// The shared rules against the Swift ones they replace: the same cards, the same moves, and every
/// line, review sentence, refusal and computer choice compared. Goes when the Swift rules go.
final class SharedSheepheadTests: XCTestCase {
    private static let hands = 7

    private struct Seen {
        var leaster = false, redeal = false, alone = false, partner = false, secret = false
        var pickerHoldsJack = false, jackBuried = false, black = false, red = false, twoDoublers = false
        var labels: Set<String> = []
    }

    /// Every table size, skill and way of settling a hand nobody picks; half with the computer's
    /// choices, and half with any legal move, which passes, picks and buries as no computer would.
    func testWholeHandsMatchTheOldEngine() throws {
        var seen = Seen()
        var seed: UInt64 = 0
        for players in 3...6 {
            for allPass in SheepheadConfig.AllPass.allCases {
                for skill in Difficulty.allCases {
                    for anyLegal in [false, true] {
                        seed += 1
                        // "You" takes different verbs from a name.
                        let names = [seed % 3 == 0 ? "You" : "Ann", "Bo", "Cy", "Di", "Ed", "Fay"]
                        let config = SheepheadConfig(names: names, players: players, difficulty: skill, allPass: allPass,
                                                     blackQueenDoubler: true, redQueenDoubler: true, redealDoubler: true)
                        try playBoth(config, seed: seed, anyLegal: anyLegal, seen: &seen)
                    }
                }
            }
        }
        XCTAssert(seen.leaster, "no leaster was played, so its sentences were not compared")
        XCTAssert(seen.redeal, "no hand was thrown in, so its sentences were not compared")
        XCTAssert(seen.alone, "no picker played alone, so those sentences were not compared")
        XCTAssert(seen.partner, "no partner was shown, so those sentences were not compared")
        XCTAssert(seen.secret, "the viewer was never the secret partner, so those sentences were not compared")
        XCTAssert(seen.pickerHoldsJack, "the viewer never picked with the jack of diamonds")
        XCTAssert(seen.jackBuried, "the jack of diamonds was never buried, so that summary was not compared")
        XCTAssert(seen.black && seen.red && seen.twoDoublers, "not every doubler came up")
        XCTAssertGreaterThanOrEqual(seen.labels.count, 6, "\(seen.labels)")
    }

    private func playBoth(_ config: SheepheadConfig, seed: UInt64, anyLegal: Bool, seen: inout Seen) throws {
        let viewer = Int(seed) % config.players
        var old = SheepheadGame.createGame(config)
        var oldRng = RandomSource(seed: seed)
        var dice = RandomSource(seed: seed &+ 1000)
        let deal = Dealer(seed: seed, players: config.players)
        let now = try SharedSheepheadTable(config: SharedSheephead.Config(config), scripts: web, viewer: viewer, random: deal.next)
        let game = "seed \(seed), seat \(viewer)"

        func both(_ seat: Int, _ action: SheepheadAction) {
            let a = SheepheadGame.applyAction(&old, seat: seat, action: action, rng: &oldRng)
            let b = now.apply(seat: seat, action)
            XCTAssertEqual(a.ok, b.ok, "\(game): \(action)")
            XCTAssertEqual(a.fault, b.fault, "\(game): \(action)")
            XCTAssertEqual(a.reason, b.reason.map(sentence), "\(game): \(action)")
        }

        func compare() throws {
            XCTAssertEqual(old.log.events(for: viewer).map { "\($0.kind) \($0.text)" },
                           now.state.log.events(for: viewer).map { "\($0.kind) \($0.text)" }, game)
            XCTAssertEqual(SheepheadReview.status(old, seat: viewer), now.status, game)
            XCTAssertEqual(SheepheadReview.prompt(old, seat: viewer), try now.say("prompt"), game)
            XCTAssertEqual(SheepheadReview.hand(old, seat: viewer), try now.say("hand"), game)
            XCTAssertEqual(SheepheadReview.trick(old, seat: viewer), try now.say("trick"), game)
            XCTAssertEqual(SheepheadReview.lastTrick(old, seat: viewer), try now.say("lastTrick"), game)
            XCTAssertEqual(SheepheadReview.scores(old, seat: viewer), try now.say("scores"), game)
            XCTAssertEqual(SheepheadReview.picker(old, seat: viewer), try now.say("picker"), game)
            XCTAssertEqual(SheepheadReview.cardsPlayed(old, seat: viewer), try now.say("cardsPlayed"), game)
            XCTAssertEqual(SheepheadReview.playOrder(old, seat: viewer), try now.say("playOrder"), game)
            XCTAssertEqual(SheepheadReview.resultHeadline(old, seat: viewer), try now.say("result"), game)
            XCTAssertEqual(SheepheadReview.blindReveal(old), try now.say("reveal"), game)

            XCTAssertEqual(SheepheadGame.seatToAct(old), now.seatToAct, game)
            XCTAssertEqual(SheepheadGame.canDeal(old), now.canDeal, game)
            if old.phase == .play, old.turn == viewer {
                for c in old.players[viewer].hand {
                    XCTAssertEqual(SheepheadGame.whyNot(old, seat: viewer, card: c), now.whyNot(c).map(sentence), "\(game): \(c)")
                }
            }

            // What the screen draws, apart from what this seat may not see and what isn't kept.
            let over = old.phase == .handOver, mine = over || old.picker == viewer
            var drawn = old
            for seat in drawn.players.indices where seat != viewer { drawn.players[seat].hand = [] }
            drawn.blind = []
            if !over { drawn.dealt = nil }
            if !mine {
                drawn.buried = []
                drawn.pickedUp = []
                if !old.partnerRevealed { drawn.alone = false }
            }
            if !over, !old.partnerRevealed, old.partner != viewer { drawn.partner = nil }
            drawn.doublers = old.doublers.filter { over || $0.player == viewer }
            drawn.config = now.state.config
            drawn.log = now.state.log
            // Compared as text below, because the winners may be in another order.
            drawn.result = now.state.result
            drawn.history = now.state.history
            XCTAssertEqual(drawn, now.state, game)
            XCTAssertEqual(old.result.map(text), now.state.result.map(text), game)
            XCTAssertEqual(old.history.map(row), now.state.history.map(row), game)
            for c in old.players[viewer].hand {
                XCTAssertEqual(SheepheadReview.describe(c, in: old, seat: viewer),
                               SheepheadReview.describe(c, in: now.state, seat: viewer), game)
            }
            for seat in old.players.indices {
                XCTAssertEqual(SheepheadReview.roleTags(old, of: seat, seat: viewer),
                               SheepheadReview.roleTags(now.state, of: seat, seat: viewer), game)
            }
        }

        try compare()
        both(0, .start)
        var moves = 0
        while moves < 5000, old.history.count < Self.hands {
            moves += 1
            try compare()
            look(old, viewer: viewer, seen: &seen)
            guard let seat = SheepheadGame.seatToAct(old) else {
                both(0, .nextHand)
                continue
            }
            var luck = RandomSource(seed: UInt64(moves))
            var choice = try XCTUnwrap(SheepheadAI.decide(old, seat: seat, rng: &luck))
            deal.choose(with: RandomSource(seed: UInt64(moves)), from: max(1, SheepheadGame.legalPlays(old, seat: seat).count))
            XCTAssertEqual(choice, try now.decide(seat: seat), game)
            deal.choose(with: nil, from: 0)

            if dice.chance(0.25) {
                for (who, action) in refused(old, seat: seat, dice: &dice) { both(who, action) }
            }
            if anyLegal { choice = any(old, seat: seat, dice: &dice) }
            both(seat, choice)
        }
        try compare()
        look(old, viewer: viewer, seen: &seen)
        XCTAssertEqual(now.state.history.count, Self.hands, game)
        XCTAssert(now.state.history.allSatisfy { $0.problems.isEmpty }, game)
    }

    private func look(_ s: SheepheadState, viewer: Int, seen: inout Seen) {
        let jack = s.spec.partner && s.players[viewer].hand.contains(SheepheadGame.partnerCard)
        if s.isLeaster, s.result != nil { seen.leaster = true }
        if s.redealDoubler { seen.redeal = true }
        if s.spec.partner, s.partnerRevealed, s.alone { seen.alone = true }
        if s.partnerRevealed, s.partner != nil { seen.partner = true }
        if jack, s.phase == .play, s.partner == viewer { seen.secret = true }
        if jack, s.phase == .bury, s.picker == viewer { seen.pickerHoldsJack = true }
        if s.spec.partner, s.result != nil, s.buried.contains(SheepheadGame.partnerCard) { seen.jackBuried = true }
        if s.doublers.contains(where: { $0.kind == .black }) { seen.black = true }
        if s.doublers.contains(where: { $0.kind == .red }) { seen.red = true }
        if let r = s.result {
            if r.factor >= 4 { seen.twoDoublers = true }
            seen.labels.insert(r.label)
        }
    }

    /// Moves that must be refused, in the same words.
    private func refused(_ s: SheepheadState, seat: Int, dice: inout RandomSource) -> [(Int, SheepheadAction)] {
        let other = (seat + 1) % s.seats
        let mine = s.players[seat].hand, theirs = s.players[other].hand
        var out: [(Int, SheepheadAction)] = [(other, .pick), (other, .pass), (other, .play(mine[0])), (seat, .nextHand), (seat, .start)]
        if theirs.count > 1 { out.append((other, .bury([theirs[0], theirs[1]]))) }
        if s.phase == .bury {
            out.append((seat, .bury([mine[0]])))
            out.append((seat, .bury([mine[0], mine[0]])))
            out.append((seat, .bury([mine[0], theirs[0]])))
        }
        if let first = theirs.first { out.append((seat, .play(first))) }
        if s.phase == .play {
            let bad = mine.filter { SheepheadGame.whyNot(s, seat: seat, card: $0) != nil }
            if !bad.isEmpty { out.append((seat, .play(bad[dice.nextInt(below: bad.count)]))) }
        }
        return out
    }

    /// Any legal move. One hand in three is passed all the way round.
    private func any(_ s: SheepheadState, seat: Int, dice: inout RandomSource) -> SheepheadAction {
        let hand = s.players[seat].hand
        switch s.phase {
        case .pick:
            return s.handNumber % 3 == 0 || dice.nextInt(below: 3) > 0 ? .pass : .pick
        case .bury:
            // The jack when it is held, half the time, because no computer buries it.
            let jack = hand.contains(SheepheadGame.partnerCard) && dice.chance(0.5)
            let first = jack ? SheepheadGame.partnerCard : hand[dice.nextInt(below: hand.count)]
            let rest = hand.filter { $0 != first }
            return .bury([first, rest[dice.nextInt(below: rest.count)]])
        default:
            let legal = SheepheadGame.legalPlays(s, seat: seat)
            return .play(legal[dice.nextInt(below: legal.count)])
        }
    }

    private func text(_ r: SheepheadResult) -> String {
        "\(r.leaster) \(r.pickerPoints) \(r.opponentPoints) \(r.buriedPoints) \(r.pickerWins) \(r.multiplier) \(r.factor) "
            + "\(r.label) \(r.deltas) \(r.winners.sorted()) \(r.summary)"
    }

    /// What the Hands played table shows, and the rest of what is kept.
    private func row(_ h: SheepheadHandRecord) -> String {
        "\(h.handNumber) \(h.dealer) \(h.names) \(h.picker ?? -1) \(h.partner ?? -1) \(h.alone) \(h.isLeaster) "
            + "\(h.buried.map(\.id)) \(h.points) \(h.tricksWon) \(h.scoresAfter) \(text(h.result))"
    }

    /// The shared rules give a reason as part of a sentence, and the old ones as a whole one.
    private func sentence(_ reason: String) -> String {
        reason.prefix(1).uppercased() + reason.dropFirst() + (reason.hasSuffix(".") ? "" : ".")
    }

    /// The computer's skill can change between hands.
    func testSkillCanBeChanged() throws {
        let table = try SharedSheepheadTable(config: SharedSheephead.Config(SheepheadConfig(difficulty: .hard)), scripts: web)
        try table.configure(SharedSheephead.Changes(difficulty: .easy))
        XCTAssert(try table.rules.save().contains("\"difficulty\":\"easy\""))
    }
}

/// Random numbers for the shared rules: the first dealer, then a shuffle for each deal.
private final class Dealer {
    private let first: Double
    private let deal: SameDeal
    private var started = false
    /// Where the numbers come from while the computer is choosing.
    private var choosing: RandomSource?
    private var legal = 0
    private var chance = true

    init(seed: UInt64, players: Int) {
        var rng = RandomSource(seed: seed)
        first = (Double(rng.nextInt(below: players)) + 0.5) / Double(players)
        deal = SameDeal(rng: rng, pack: SheepheadCards.deck(for: players), suits: [.clubs, .spades, .hearts, .diamonds],
                        ranks: [.ace, .ten, .king, .queen, .jack, .nine, .eight, .seven])
    }

    func choose(with rng: RandomSource?, from legal: Int) {
        choosing = rng
        self.legal = legal
        chance = true
    }

    /// The computer's first number is its chance, and its second the card it picks by chance.
    func next() -> Double {
        if choosing != nil {
            guard chance else { return (Double(choosing!.nextInt(below: legal)) + 0.5) / Double(legal) }
            chance = false
            return choosing!.nextUnit()
        }
        guard started else {
            started = true
            return first
        }
        return deal.next()
    }
}
