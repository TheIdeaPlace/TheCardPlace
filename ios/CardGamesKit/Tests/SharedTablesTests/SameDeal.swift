import CardCore
import Foundation

/// The repository's `web` folder.
let web = URL(fileURLWithPath: #filePath)
    .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
    .deletingLastPathComponent().deletingLastPathComponent().appendingPathComponent("web")

/// Gives the shared rules the random numbers that make them deal what the Swift rules would from
/// the same seed. The two turn a number into a card differently, so the same numbers would not.
final class SameDeal {
    private var rng: RandomSource
    private var numbers: [Double] = []
    private let pack: [Card]
    private let suits: [Suit]
    private let ranks: [Rank]
    private var dealerSeats: Int

    /// - Parameters:
    ///   - pack: the pack the Swift rules shuffle.
    ///   - suits: the order of the suits in the pack the shared rules shuffle.
    ///   - dealerSeats: for a game that draws its first dealer after the first shuffle, how many seats.
    convenience init(seed: UInt64, pack: [Card], suits: [Suit], dealerSeats: Int = 0) {
        self.init(rng: RandomSource(seed: seed), pack: pack, suits: suits, dealerSeats: dealerSeats)
    }

    /// - Parameter ranks: the order of the ranks in the shared rules' pack.
    init(rng: RandomSource, pack: [Card], suits: [Suit], ranks: [Rank] = Rank.allCases.reversed(), dealerSeats: Int = 0) {
        self.rng = rng
        self.pack = pack
        self.suits = suits
        self.ranks = ranks
        self.dealerSeats = dealerSeats
    }

    func next() -> Double {
        if numbers.isEmpty {
            let want = pack.shuffled(with: &rng)
            var theirs = suits.flatMap { s in ranks.map { Card($0, s) } }.filter(pack.contains)
            for i in stride(from: theirs.count - 1, to: 0, by: -1) {
                let j = theirs.firstIndex(of: want[i])!
                theirs.swapAt(i, j)
                numbers.append((Double(j) + 0.5) / Double(i + 1))
            }
            if dealerSeats > 0 {
                numbers.append((Double(rng.nextInt(below: dealerSeats)) + 0.5) / Double(dealerSeats))
                dealerSeats = 0
            }
        }
        return numbers.removeFirst()
    }
}
