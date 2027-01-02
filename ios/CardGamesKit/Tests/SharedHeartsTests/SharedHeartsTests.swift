import CardCore
import HeartsEngine
import XCTest
@testable import SharedHearts
@testable import SharedRules

/// The shared rules against the Swift ones they replace: the same cards, the same moves, and every
/// line, review sentence, refusal and computer choice compared. Goes when the Swift rules go.
final class SharedHeartsTests: XCTestCase {
    private let web = URL(fileURLWithPath: #filePath)
        .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
        .deletingLastPathComponent().deletingLastPathComponent().appendingPathComponent("web")

    /// Gives the shared rules' shuffle the numbers that make it deal what the Swift shuffle would.
    /// The two start from packs in a different order, so the same numbers would not.
    private final class SameDeal {
        private var rng: RandomSource
        private var numbers: [Double] = []
        init(seed: UInt64) { rng = RandomSource(seed: seed) }

        func next() -> Double {
            if numbers.isEmpty {
                let want = Card.fullDeck.shuffled(with: &rng)
                var pack = HeartsCards.suitOrder.flatMap { s in Rank.allCases.reversed().map { Card($0, s) } }
                for i in stride(from: pack.count - 1, to: 0, by: -1) {
                    let j = pack.firstIndex(of: want[i])!
                    pack.swapAt(i, j)
                    numbers.append((Double(j) + 0.5) / Double(i + 1))
                }
            }
            return numbers.removeFirst()
        }
    }

    /// Every target from every seat, half with the computer's choices and half with any legal pass
    /// and card. A target of 1 ends at the first hand, where ties are common.
    func testWholeGamesMatchTheOldEngine() throws {
        var ties = 0, moons = 0, queens = 0, seed: UInt64 = 0
        for anyLegal in [false, true] {
            for target in [1, 1, 1, 50, 100] {
                for viewer in 0..<4 {
                    seed += 1
                    let end = try playBoth(seed: seed, viewer: viewer, target: target, anyLegal: anyLegal, queens: &queens)
                    if end.winner == nil { ties += 1 }
                    moons += end.history.filter { $0.shooter != nil }.count
                }
            }
        }
        XCTAssertGreaterThan(ties, 0, "no game was tied, so the tie sentences were not compared")
        XCTAssertGreaterThan(moons, 0, "nobody shot the moon, so its sentence was not compared")
        XCTAssertGreaterThan(queens, 0, "the queen was never on the table, so P was not compared there")
    }

    private func playBoth(seed: UInt64, viewer: Int, target: Int, anyLegal: Bool, queens: inout Int) throws -> HeartsState {
        let config = HeartsConfig(names: ["Ann", "Bo", "Cy", "Di"], pointsToWin: target)
        var old = HeartsGame.createGame(config)
        var oldRng = RandomSource(seed: seed)
        var dice = RandomSource(seed: seed &+ 1000)
        let now = try SharedHeartsTable(config: config, scripts: web, viewer: viewer, random: SameDeal(seed: seed).next)
        let game = "seed \(seed), seat \(viewer)"
        // The shared rules say more at the end of a hand, so that line is made here from the old scores.
        var hands: [String] = []

        func both(_ seat: Int, _ action: HeartsAction) {
            let a = HeartsGame.applyAction(&old, seat: seat, action: action, rng: &oldRng)
            XCTAssertEqual(a, now.apply(seat: seat, action), "\(game): \(action)")
            if let h = old.history.last, old.history.count > hands.count {
                func each(_ n: [Int]) -> String { Prose.list(zip(config.names, n).map { "\($0) \($1)" }) }
                hands.append("Hand \(h.deal) over. This hand, \(each(h.points)). Scores, \(each(h.scores)).")
            }
        }

        func compare() throws {
            XCTAssertEqual(lines(old, viewer, hands: hands), lines(now.state, viewer), game)
            XCTAssertEqual(HeartsReview.status(old, seat: viewer), now.status, game)
            XCTAssertEqual(HeartsReview.hand(old, seat: viewer), try now.say("hand"), game)
            // The shared sentence says "Clubs were led".
            XCTAssertEqual(HeartsReview.trick(old, seat: viewer).replacingOccurrences(of: " was led.", with: " were led."),
                           try now.say("trick"), game)
            XCTAssertEqual(HeartsReview.lastTrick(old, seat: viewer), try now.say("lastTrick"), game)
            XCTAssertEqual(HeartsReview.scores(old, seat: viewer), try now.say("scores"), game)
            var points = HeartsReview.pointsSoFar(old, seat: viewer)
            if old.trick.contains(where: { $0.card == HeartsCards.queenOfSpades }) {
                queens += 1
                points = points.replacingOccurrences(of: "has not been played.", with: "is in this trick.")
            }
            XCTAssertEqual(points, try now.say("pointsSoFar"), game)
            XCTAssertEqual(HeartsReview.cardsPlayed(old, seat: viewer), try now.say("cardsPlayed"), game)
            XCTAssertEqual(HeartsReview.playOrder(old, seat: viewer), try now.say("playOrder"), game)
            XCTAssertEqual(HeartsReview.who(old, seat: viewer), try now.say("who"), game)

            XCTAssertEqual(HeartsGame.seatToAct(old), now.seatToAct, game)
            XCTAssertEqual(HeartsGame.canDeal(old), now.canDeal, game)
            if old.phase == .play, old.turn == viewer {
                for c in old.players[viewer].hand {
                    XCTAssertEqual(HeartsGame.whyNot(old, seat: viewer, card: c), now.whyNot(c), "\(game): \(c)")
                }
            }

            // What the screen draws, apart from what this seat may not see.
            var drawn = old
            for seat in 0..<4 {
                if seat != viewer {
                    drawn.players[seat].hand = []
                    drawn.received[seat] = nil
                }
                if drawn.passing[seat] != nil { drawn.passing[seat] = [] }
            }
            drawn.log = now.state.log
            XCTAssertEqual(drawn, now.state, game)
        }

        try compare()
        both(0, .start)
        var moves = 0
        while old.phase != .gameOver, moves < 5000 {
            moves += 1
            try compare()
            guard let seat = HeartsGame.seatToAct(old) else {
                both(0, .nextHand)
                continue
            }
            let hand = old.players[seat].hand
            var choice = try XCTUnwrap(HeartsAI.decide(old, seat: seat, rng: &dice))
            XCTAssertEqual(choice, try now.decide(seat: seat), game)
            // Moves that must be refused, in the same words.
            if dice.chance(0.25) {
                both((seat + 1) % 4, .play(hand[0]))
                both(seat, .pass(Array(hand.prefix(2))))
                both(seat, .nextHand)
                both(seat, .pass([hand[0], hand[0], hand[hand.count - 1]]))
                let bad = hand.filter { HeartsGame.whyNot(old, seat: seat, card: $0) != nil }
                if !bad.isEmpty { both(seat, .play(bad[dice.nextInt(below: bad.count)])) }
            }
            // Any legal move reaches hands the computer never would, and cards passed in any order.
            if anyLegal, old.phase == .play {
                let legal = HeartsGame.legalPlays(old, seat: seat)
                choice = .play(legal[dice.nextInt(below: legal.count)])
            } else if anyLegal {
                choice = .pass(Array(hand.shuffled(with: &dice).prefix(3)))
            }
            both(seat, choice)
        }
        try compare()
        XCTAssertEqual(now.state.phase, .gameOver, game)
        return now.state
    }

    /// What a seat heard, with the old rules' end of each hand replaced by `hands`. The line about
    /// reaching the target is new, and has its own test.
    private func lines(_ s: HeartsState, _ seat: Int, hands: [String]? = nil) -> [String] {
        var hands = hands
        return s.log.events(for: seat).filter { !$0.text.hasSuffix("so the game is over.") }.map {
            let text = $0.kind == .hand ? hands?.removeFirst() ?? $0.text : $0.text
            return "\($0.kind) \(text)"
        }
    }

    func testTheEndOfAHandSaysTheScoresAndWhoReachedTheTarget() throws {
        let config = HeartsConfig(names: ["Ann", "Bo", "Cy", "Di"], pointsToWin: 1)
        let table = try SharedHeartsTable(config: config, scripts: web)
        XCTAssertTrue(table.apply(seat: 0, .start).ok)
        while let seat = table.seatToAct {
            XCTAssertTrue(table.apply(seat: seat, try XCTUnwrap(table.decide(seat: seat))).ok)
        }
        let said = table.state.log.events.map(\.text)
        let scores = Prose.list(table.state.players.map { "\($0.name) \($0.score)" })
        XCTAssertTrue(said.contains("Hand 1 over. This hand, \(scores). Scores, \(scores)."), "\(said.suffix(4))")
        let reached = Prose.list(table.state.players.filter { $0.score >= 1 }.map(\.name))
        XCTAssertTrue(said.contains("\(reached) reached 1, so the game is over."), "\(said.suffix(4))")
    }

    /// Plays until three cards are on the table, and answers with the move that finishes the trick.
    private func aTrickShortOfOneCard() throws -> (table: SharedHeartsTable, seat: Int, last: HeartsAction) {
        let table = try SharedHeartsTable(config: HeartsConfig(), scripts: web)
        XCTAssertTrue(table.apply(seat: 0, .start).ok)
        while true {
            let seat = try XCTUnwrap(table.seatToAct)
            let move = try XCTUnwrap(table.decide(seat: seat))
            if table.state.trick.count == 3 { return (table, seat, move) }
            XCTAssertTrue(table.apply(seat: seat, move).ok)
        }
    }

    private func breakOnPurpose(_ table: SharedHeartsTable, _ function: String) {
        _ = table.rules.context.evaluateScript("SH.\(function) = function () { throw new Error('broken on purpose'); };")
    }

    func testAFaultInsideTheRulesIsReported() throws {
        let (table, seat, last) = try aTrickShortOfOneCard()
        breakOnPurpose(table, "Cards.beats")
        let result = table.apply(seat: seat, last)
        XCTAssertTrue(result.fault)
        XCTAssertEqual(result.reason, "the game hit a fault and cannot continue")
    }

    func testAnAnswerThatCantBeReadIsAFault() throws {
        let (table, seat, last) = try aTrickShortOfOneCard()
        breakOnPurpose(table, "View.forSeat")
        let result = table.apply(seat: seat, last)
        XCTAssertTrue(result.fault)
        XCTAssertTrue(result.reason?.contains("broken on purpose") == true, result.reason ?? "no reason")
        XCTAssertEqual(table.state.trick.count, 3, "nothing half read was kept")
    }

    func testABrokenComputerPlayerThrows() throws {
        let (table, seat, _) = try aTrickShortOfOneCard()
        breakOnPurpose(table, "AI.decide")
        XCTAssertThrowsError(try table.decide(seat: seat))
    }

    func testTwoGamesGetDifferentCards() throws {
        func deal() throws -> [Card] {
            let table = try SharedHeartsTable(config: HeartsConfig(), scripts: web)
            XCTAssertTrue(table.apply(seat: 0, .start).ok)
            return table.state.players[0].hand
        }
        XCTAssertNotEqual(try deal(), try deal())
    }

    /// A phone has no just-in-time compiler for this, so CI also runs it with that turned off. The
    /// limits are loose: they catch a move somebody would have to wait for, not a slow machine.
    func testAMoveTakesNoTimeAnybodyWouldNotice() throws {
        let clock = ContinuousClock()
        var table: SharedHeartsTable!
        let opening = try clock.measure {
            table = try SharedHeartsTable(config: HeartsConfig(), scripts: web)
            XCTAssertTrue(table.apply(seat: 0, .start).ok)
        }
        var slowest = Duration.zero, total = Duration.zero, moves = 0
        while table.state.phase != .gameOver {
            let took = try clock.measure {
                if let seat = table.seatToAct {
                    let move = try XCTUnwrap(table.decide(seat: seat))
                    XCTAssertTrue(table.apply(seat: seat, move).ok)
                } else {
                    XCTAssertTrue(table.apply(seat: 0, .nextHand).ok)
                }
            }
            slowest = max(slowest, took)
            total += took
            moves += 1
        }
        print("TIMING opening \(opening), \(moves) moves, average \(total / moves), slowest \(slowest)")
        XCTAssertLessThan(opening, .seconds(1))
        XCTAssertLessThan(slowest, .milliseconds(250))
    }
}
