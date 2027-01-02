import CardCore
import EuchreEngine
import XCTest
@testable import SharedRules
@testable import SharedTables

/// The shared rules against the Swift ones they replace: the same cards, the same moves, and every
/// line, review sentence, refusal and computer choice compared. Goes when the Swift rules go.
final class SharedEuchreTests: XCTestCase {
    private struct Seen {
        var alone = false, satOut = false, thrownIn = false, turnedDown = false, euchred = false, stuck = false
    }

    /// Every seat, half with the computer's choices and half with any legal bid and card. Hard is
    /// the skill whose only chance is in its bids, and both sides are given the same numbers there.
    func testWholeGamesMatchTheOldEngine() throws {
        var seen = Seen()
        var seed: UInt64 = 0
        for anyLegal in [false, true] {
            for (target, stick, alone) in [(5, false, true), (10, true, true), (10, false, false), (15, true, true)] {
                for viewer in 0..<4 {
                    seed += 1
                    let config = EuchreConfig(names: ["Ann", "Bo", "Cy", "Di"], difficulty: .hard, pointsToWin: target,
                                              stickTheDealer: stick, allowAlone: alone)
                    try playBoth(config, seed: seed, viewer: viewer, anyLegal: anyLegal, seen: &seen)
                }
            }
        }
        XCTAssert(seen.alone, "nobody went alone, so those sentences were not compared")
        XCTAssert(seen.satOut, "the viewer never sat out, so those sentences were not compared")
        XCTAssert(seen.thrownIn, "no hand was thrown in, so its sentences were not compared")
        XCTAssert(seen.turnedDown, "no upcard was turned down, so those sentences were not compared")
        XCTAssert(seen.euchred, "nobody was euchred, so those sentences were not compared")
        XCTAssert(seen.stuck, "the dealer was never stuck, so that refusal was not compared")
    }

    private func playBoth(_ config: EuchreConfig, seed: UInt64, viewer: Int, anyLegal: Bool, seen: inout Seen) throws {
        let carries = seed % 2 == 0
        var old = EuchreGame.createGame(config)
        if carries {
            old.gamesWon = [2, 1]
            old.gameNumber = 4
            old.dealer = 1
        }
        var oldRng = RandomSource(seed: seed)
        var dice = RandomSource(seed: seed &+ 1000)
        let deal = Dealer(seed: seed, drawsDealer: !carries)
        let match = carries ? SharedEuchre.Match(gamesWon: [2, 1], gameNumber: 4, dealer: 1) : nil
        let now = try SharedEuchreTable(config: SharedEuchre.Config(config, match: match), scripts: web, viewer: viewer,
                                        random: deal.next)
        let game = "seed \(seed), seat \(viewer)"

        func both(_ seat: Int, _ action: EuchreAction) {
            let a = EuchreGame.applyAction(&old, seat: seat, action: action, rng: &oldRng)
            XCTAssertEqual(a, now.apply(seat: seat, action), "\(game): \(action)")
        }

        func compare() throws {
            XCTAssertEqual(old.log.events(for: viewer).map { "\($0.kind) \($0.text)" },
                           now.state.log.events(for: viewer).map { "\($0.kind) \($0.text)" }, game)
            XCTAssertEqual(EuchreReview.status(old, seat: viewer), now.status, game)
            XCTAssertEqual(EuchreReview.turnPrompt(old, seat: viewer), try now.say("prompt"), game)
            XCTAssertEqual(EuchreReview.hand(old, seat: viewer), try now.say("hand"), game)
            XCTAssertEqual(EuchreReview.trick(old, seat: viewer), try now.say("trick"), game)
            XCTAssertEqual(EuchreReview.lastTrick(old, seat: viewer), try now.say("lastTrick"), game)
            XCTAssertEqual(EuchreReview.scores(old, seat: viewer), try now.say("scores"), game)
            XCTAssertEqual(EuchreReview.trumpAndPartner(old, seat: viewer), try now.say("trump"), game)
            XCTAssertEqual(EuchreReview.cardsPlayed(old, seat: viewer), try now.say("cardsPlayed"), game)
            XCTAssertEqual(EuchreReview.playOrder(old, seat: viewer), try now.say("playOrder"), game)
            XCTAssertEqual(EuchreReview.handResult(old, seat: viewer), try now.say("result"), game)
            XCTAssertEqual(EuchreReview.dealReveal(old) ?? "", try now.say("reveal"), game)
            // From any other seat there is a person at the table, so it isn't only the computer.
            let who = EuchreReview.whoIsHere(old, seat: viewer)
            XCTAssertEqual(viewer == 0 ? who : who.replacingOccurrences(of: "You are playing against the computer. ", with: ""),
                           try now.say("who"), game)

            XCTAssertEqual(EuchreGame.seatToAct(old), now.seatToAct, game)
            if old.phase == .play, old.turn == viewer {
                for c in old.players[viewer].hand {
                    XCTAssertEqual(EuchreGame.whyNot(old, seat: viewer, card: c), now.whyNot(c), "\(game): \(c)")
                }
            }

            // What the screen draws, apart from what this seat may not see and what isn't kept.
            let over = old.phase == .handOver || old.phase == .gameOver
            var drawn = old
            for seat in 0..<4 where seat != viewer { drawn.players[seat].hand = [] }
            if !over {
                drawn.kitty = []
                drawn.dealt = nil
                if old.dealer != viewer { drawn.discard = nil }
            }
            drawn.result?.summary = ""
            drawn.bidLog = []
            drawn.log = now.state.log
            drawn.history = now.state.history
            XCTAssertEqual(drawn, now.state, game)
            XCTAssertEqual(old.history.map(row), now.state.history.map(row), game)
        }

        try compare()
        both(0, .start)
        var moves = 0
        // Random play can go on for ever without stick the dealer, so those games stop after a few hands.
        while old.phase != .gameOver, moves < 5000, !(anyLegal && old.handNumber > 12) {
            moves += 1
            try compare()
            seen.alone = seen.alone || old.alone
            seen.satOut = seen.satOut || (old.phase == .play && old.sittingOut == viewer)
            seen.thrownIn = seen.thrownIn || old.result?.thrownIn == true
            seen.turnedDown = seen.turnedDown || (old.phase == .play && old.upcardStatus == .turnedDown)
            seen.euchred = seen.euchred || old.result?.euchred == true
            guard let seat = EuchreGame.seatToAct(old) else {
                both(0, .nextHand)
                continue
            }
            var luck = RandomSource(seed: UInt64(moves))
            var choice = try XCTUnwrap(EuchreAI.decide(old, seat: seat, rng: &luck))
            deal.choosing = RandomSource(seed: UInt64(moves))
            XCTAssertEqual(choice, try now.decide(seat: seat), game)
            deal.choosing = nil

            // Moves that must be refused, in the same words.
            let hand = old.players[seat].hand, other = (seat + 1) % 4
            if dice.chance(0.25) {
                both(other, .orderUp(alone: false))
                both(other, .pass)
                both(other, .callSuit(.clubs, alone: false))
                both(other, .discard(hand[0]))
                both(other, .play(hand[0]))
                both(seat, .nextHand)
                both(seat, .start)
                if let denied = old.deniedSuit { both(seat, .callSuit(denied, alone: false)) }
                if old.phase == .discard { both(seat, .discard(old.players[other].hand[0])) }
                let bad = old.phase == .play ? hand.filter { EuchreGame.whyNot(old, seat: seat, card: $0) != nil } : []
                if !bad.isEmpty { both(seat, .play(bad[dice.nextInt(below: bad.count)])) }
            }
            if config.stickTheDealer, old.phase == .bid2, old.dealer == seat {
                seen.stuck = true
                both(seat, .pass)
            }
            if anyLegal { choice = any(old, seat: seat, dice: &dice) }
            both(seat, choice)
        }
        try compare()
        if !anyLegal { XCTAssertEqual(now.state.phase, .gameOver, game) }
    }

    /// Any legal move, which reaches bids and hands the computer never would.
    private func any(_ s: EuchreState, seat: Int, dice: inout RandomSource) -> EuchreAction {
        let hand = s.players[seat].hand
        switch s.phase {
        case .bid1:
            return dice.nextInt(below: 6) == 0 ? .orderUp(alone: dice.chance(0.5)) : .pass
        case .bid2:
            if dice.nextInt(below: 4) > 0, !(s.config.stickTheDealer && s.dealer == seat) { return .pass }
            let suits = EuchreCards.suits.filter { $0 != s.deniedSuit }
            return .callSuit(suits[dice.nextInt(below: suits.count)], alone: dice.chance(0.5))
        case .discard:
            return .discard(hand[dice.nextInt(below: hand.count)])
        default:
            let legal = EuchreGame.legalPlays(s, seat: seat)
            return .play(legal[dice.nextInt(below: legal.count)])
        }
    }

    /// What the Hands played table shows.
    private func row(_ h: EuchreHandRecord) -> String {
        "\(h.handNumber) \(h.gameNumber) \(h.dealer) \(h.trump?.name ?? "") \(h.maker ?? -1) \(h.alone) \(h.result.thrownIn) \(h.result.label)"
    }

    /// The computer's skill can change between hands.
    func testSkillCanBeChanged() throws {
        let table = try SharedEuchreTable(config: SharedEuchre.Config(EuchreConfig(difficulty: .hard)), scripts: web)
        try table.configure(["difficulty": Difficulty.easy.rawValue])
        XCTAssert(try table.rules.save().contains("\"difficulty\":\"easy\""))
    }
}

/// Random numbers for the shared rules: the first dealer, when one is drawn, then a shuffle for
/// each hand.
private final class Dealer {
    /// Where the numbers come from while the computer is choosing.
    var choosing: RandomSource?
    private let seed: UInt64
    private let drawsDealer: Bool
    private var deal: SameDeal?

    init(seed: UInt64, drawsDealer: Bool) {
        self.seed = seed
        self.drawsDealer = drawsDealer
    }

    func next() -> Double {
        if choosing != nil { return choosing!.nextUnit() }
        if let deal { return deal.next() }
        var rng = RandomSource(seed: seed)
        let first = drawsDealer ? (Double(rng.nextInt(below: EuchreGame.seats)) + 0.5) / Double(EuchreGame.seats) : nil
        let made = SameDeal(rng: rng, pack: EuchreCards.deck, suits: EuchreCards.suits)
        deal = made
        return first ?? made.next()
    }
}
