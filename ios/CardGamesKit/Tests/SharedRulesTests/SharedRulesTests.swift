import XCTest
@testable import SharedRules

final class SharedRulesTests: XCTestCase {
    private let web = URL(fileURLWithPath: #filePath)
        .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
        .deletingLastPathComponent().deletingLastPathComponent().appendingPathComponent("web")
    private let names = #"{"names":["Ann","Bob","Cy","Di"]}"#
    private let start = #"{"type":"start"}"#

    private func object(_ json: String) throws -> [String: Any] {
        try XCTUnwrap(JSONSerialization.jsonObject(with: Data(json.utf8)) as? [String: Any])
    }

    /// The same seeded games as Node and the Windows app, word for word and card for card.
    func testRecordedGamesComeOutTheSame() throws {
        let folder = web.appendingPathComponent("shared/tests/conformance")
        let play = try String(contentsOf: folder.appendingPathComponent("play.js"), encoding: .utf8)
        let data = try Data(contentsOf: folder.appendingPathComponent("games.json"))
        let games = try XCTUnwrap(JSONSerialization.jsonObject(with: data) as? [[String: Any]])
        XCTAssertEqual(Set(games.compactMap { $0["game"] as? String }).count, 5)

        for var game in games {
            let expected = try XCTUnwrap(game.removeValue(forKey: "expect") as? [String: Any])
            let name = try XCTUnwrap(game["game"] as? String)
            let rules = try SharedRules(game: name, scripts: web)
            rules.context.evaluateScript(play)
            let input = String(decoding: try JSONSerialization.data(withJSONObject: game), as: UTF8.self)
            let answer = rules.context.objectForKeyedSubscript("playConformanceGame").call(withArguments: [input])
            XCTAssertNil(rules.context.exception, "\(name): \(String(describing: rules.context.exception))")
            let got = try object(try XCTUnwrap(answer?.toString()))
            XCTAssertEqual(got as NSDictionary, expected as NSDictionary, "\(name), seed \(game["seed"] ?? "")")
        }
    }

    func testARefusalSaysWhyAndChangesNothing() throws {
        let rules = try SharedRules(game: "hearts", scripts: web, seed: 5)
        try rules.create(config: names)
        _ = try rules.apply(seat: 0, action: start)
        let before = try rules.save()
        let answer = try object(rules.apply(seat: 0, action: #"{"type":"pass","cards":["2C"]}"#))
        XCTAssertEqual(answer["ok"] as? Bool, false)
        XCTAssertEqual(answer["reason"] as? String, "pass exactly 3 cards")
        XCTAssertEqual(try rules.save(), before)
    }

    func testRealPlayIsNotSeeded() throws {
        func deal() throws -> String {
            let rules = try SharedRules(game: "hearts", scripts: web)
            try rules.create(config: names)
            _ = try rules.apply(seat: 0, action: start)
            return try rules.save()
        }
        XCTAssertNotEqual(try deal(), try deal())
    }

    func testAMissingGameSaysSo() {
        XCTAssertThrowsError(try SharedRules(game: "snap", scripts: web)) {
            XCTAssertEqual($0 as? SharedRules.Problem, .missingScript("snap/js/cards.js"))
        }
    }

    func testALateTimerNeverPlaysAPersonsCard() throws {
        let rules = try SharedRules(game: "hearts", scripts: web, seed: 5)
        try rules.create(config: names)
        _ = try rules.apply(seat: 0, action: start)
        XCTAssertEqual(try rules.seatToAct(), 0)
        XCTAssertThrowsError(try rules.botMove())
        try rules.sit(seat: 0, occupant: "away")
        XCTAssertEqual(try rules.botMove(), 0)
    }

    func testABadSaveIsRefusedAndTheTableCarriesOn() throws {
        let rules = try SharedRules(game: "hearts", scripts: web, seed: 5)
        try rules.create(config: names)
        let before = try rules.save()
        for bad in ["{}", "null", "not json"] { XCTAssertThrowsError(try rules.load(bad)) }
        XCTAssertEqual(try rules.save(), before)
    }
}
