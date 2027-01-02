import CardCore
import SpadesEngine
import XCTest
@testable import SharedRules
@testable import SharedTables

/// The shared rules against the Swift ones they replace: the same cards, the same moves, and every
/// line, review sentence, refusal and computer choice compared. Goes when the Swift rules go.
final class SharedSpadesTests: XCTestCase {
    /// Every seat, half with the computer's choices and half with any legal bid and card. A bag
    /// limit of 2 makes penalties common, and a target of 1 ends the game early.
    func testWholeGamesMatchTheOldEngine() throws {
        var said: [String] = []
        var seed: UInt64 = 0
        for anyLegal in [false, true] {
            for (target, bagLimit) in [(1, 10), (250, 10), (250, 2), (500, 10)] {
                for viewer in 0..<4 {
                    seed += 1
                    said += try playBoth(seed: seed, viewer: viewer, target: target, bagLimit: bagLimit, anyLegal: anyLegal)
                }
            }
        }
        XCTAssert(said.contains { $0.hasSuffix("nil came in.") }, "no nil came in, so its sentence was not compared")
        XCTAssert(said.contains { $0.contains("nil went down") }, "no nil went down, so its sentences were not compared")
        XCTAssert(said.contains { $0.contains("bag bin") }, "nobody filled the bag bin, so its sentence was not compared")
    }

    private func playBoth(seed: UInt64, viewer: Int, target: Int, bagLimit: Int, anyLegal: Bool) throws -> [String] {
        let config = SpadesConfig(names: ["Ann", "Bo", "Cy", "Di"], pointsToWin: target, bagLimit: bagLimit)
        var old = SpadesGame.createGame(config)
        var oldRng = RandomSource(seed: seed)
        var dice = RandomSource(seed: seed &+ 1000)
        let deal = SameDeal(seed: seed, pack: SpadesCards.newDeck(), suits: SpadesCards.suitOrder, dealerSeats: SpadesGame.seats)
        let now = try SharedSpadesTable(config: config, scripts: web, viewer: viewer, random: deal.next)
        let game = "seed \(seed), seat \(viewer)"

        func both(_ seat: Int, _ action: SpadesAction) {
            let a = SpadesGame.applyAction(&old, seat: seat, action: action, rng: &oldRng)
            XCTAssertEqual(a, now.apply(seat: seat, action), "\(game): \(action)")
        }

        // The shared sentences say "Clubs were led".
        func led(_ text: String) -> String { text.replacingOccurrences(of: " was led.", with: " were led.") }

        func compare() throws {
            XCTAssertEqual(old.log.events(for: viewer).map { "\($0.kind) \($0.text)" },
                           now.state.log.events(for: viewer).map { "\($0.kind) \($0.text)" }, game)
            XCTAssertEqual(led(SpadesReview.status(old, seat: viewer)), now.status, game)
            XCTAssertEqual(SpadesReview.hand(old, seat: viewer), try now.say("hand"), game)
            XCTAssertEqual(led(SpadesReview.trick(old)), try now.say("trick"), game)
            XCTAssertEqual(SpadesReview.lastTrick(old), try now.say("lastTrick"), game)
            XCTAssertEqual(SpadesReview.scores(old), try now.say("scores"), game)
            XCTAssertEqual(SpadesReview.contract(old, seat: viewer), try now.say("contract"), game)
            XCTAssertEqual(SpadesReview.cardsPlayed(old, seat: viewer), try now.say("cardsPlayed"), game)
            XCTAssertEqual(SpadesReview.playOrder(old), try now.say("playOrder"), game)
            XCTAssertEqual(SpadesReview.whoIsHere(old, seat: viewer), try now.say("who"), game)

            XCTAssertEqual(SpadesGame.seatToAct(old), now.seatToAct, game)
            XCTAssertEqual(SpadesGame.canDeal(old), now.canDeal, game)
            XCTAssertEqual(SpadesGame.legalBids(old, seat: viewer), now.legalBids, game)
            if old.phase == .play, old.turn == viewer {
                for c in old.players[viewer].hand {
                    XCTAssertEqual(SpadesGame.whyNot(old, seat: viewer, card: c), now.whyNot(c), "\(game): \(c)")
                }
            }

            // What the screen draws, apart from what this seat may not see.
            var drawn = old
            for seat in 0..<4 where seat != viewer { drawn.players[seat].hand = [] }
            drawn.log = now.state.log
            XCTAssertEqual(drawn, now.state, game)
        }

        try compare()
        both(0, .start)
        var moves = 0
        // Random bids can lose points for ever, so those games stop after a few hands.
        while old.phase != .gameOver, moves < 5000, !(anyLegal && old.dealNumber > 8) {
            moves += 1
            try compare()
            guard let seat = SpadesGame.seatToAct(old) else {
                both(0, .nextHand)
                continue
            }
            var choice = try XCTUnwrap(SpadesAI.decide(old, seat: seat, rng: &dice))
            XCTAssertEqual(choice, try now.decide(seat: seat), game)
            // Moves that must be refused, in the same words.
            if dice.chance(0.25) {
                let hand = old.players[seat].hand
                both((seat + 1) % 4, .play(hand[0]))
                both((seat + 1) % 4, .bid(3))
                both(seat, .bid(14))
                both(seat, .nextHand)
                both(seat, .start)
                let bad = hand.filter { SpadesGame.whyNot(old, seat: seat, card: $0) != nil }
                if !bad.isEmpty { both(seat, .play(bad[dice.nextInt(below: bad.count)])) }
            }
            // Any legal move reaches bids and hands the computer never would.
            if anyLegal, old.phase == .play {
                let legal = SpadesGame.legalPlays(old, seat: seat)
                choice = .play(legal[dice.nextInt(below: legal.count)])
            } else if anyLegal {
                choice = .bid(dice.nextInt(below: 5))
            }
            both(seat, choice)
        }
        try compare()
        if !anyLegal { XCTAssertEqual(now.state.phase, .gameOver, game) }
        return now.state.log.events.map(\.text)
    }
}
