import Foundation
import JavaScriptCore

/// One table of one game, run by the shared JavaScript rules (`web/<game>/js`),
/// the same files the browser, the online rooms and the Windows app run.
/// Everything in and out is JSON, exactly what `web/shared/js/host.js` describes.
///
/// Use one instance from one thread at a time.
public final class SharedRules {
    /// Once a game is under way, a thrown error may leave a move half made: drop the table and
    /// load the last save.
    public enum Problem: Error, Equatable {
        case missingScript(String)
        case script(String)
    }

    let context: JSContext
    private let host: JSValue

    /// - Parameters:
    ///   - game: the game's folder under `web/`, such as "hearts".
    ///   - scripts: a folder laid out as `web/` is: `<game>/js/…` and `shared/js/host.js`.
    ///   - seed: a fixed seed for tests and demos; leave out for play.
    ///   - random: numbers from 0 up to but not including 1, for tests that need particular
    ///     cards. Left out, the system's generator is used.
    public init(game: String, scripts: URL, seed: UInt32? = nil, random: (() -> Double)? = nil) throws {
        guard let context = JSContext() else { throw Problem.script("no JavaScript context") }
        self.context = context
        // words.js holds a game's review sentences. Not every game has one yet.
        let words = "\(game)/js/words.js"
        let hasWords = FileManager.default.fileExists(atPath: scripts.appendingPathComponent(words).path)
        for file in ["cards", "game", "ai", "view"].map({ "\(game)/js/\($0).js" })
            + (hasWords ? [words] : []) + ["shared/js/host.js"] {
            let url = scripts.appendingPathComponent(file)
            guard let source = try? String(contentsOf: url, encoding: .utf8) else {
                throw Problem.missingScript(file)
            }
            context.evaluateScript(source, withSourceURL: url)
            if let error = context.exception { throw Problem.script("\(file): \(error)") }
        }
        guard let host = context.evaluateScript("SH.Host"), host.isObject else {
            throw Problem.script("host.js did not load")
        }
        self.host = host
        if let seed {
            try call("useSeed", seed)
        } else {
            let next: @convention(block) () -> Double = { random?() ?? Double.random(in: 0..<1) }
            try call("useRandom", JSValue(object: next, in: context) as Any)
        }
    }

    /// Makes the table, without dealing. Occupants are "human", "bot" or "away", one per seat.
    /// Ask for `events` from -1 afterwards.
    public func create(config: String, occupants: String? = nil) throws {
        try call("create", config, occupants ?? NSNull())
    }

    public func save() throws -> String { try text("save") }

    /// Brings a saved game back, and returns where to ask for `events` from.
    @discardableResult
    public func load(_ json: String) throws -> Int { try number("load", json) }

    /// Changes who is in a chair: "human", "bot" or "away".
    public func sit(seat: Int, occupant: String) throws { try call("sit", seat, occupant) }

    /// Changes some settings. The engine decides when each takes effect.
    public func configure(_ changes: String) throws { try call("configure", changes) }

    /// The seat that must act, or -1 for nobody.
    public func seatToAct() throws -> Int { try number("seatToAct") }
    public func canDeal() throws -> Bool { try call("canDeal").toBool() }
    public func isOver() throws -> Bool { try call("isOver").toBool() }

    /// The engine's answer: `{"ok":true}`, or `{"ok":false,"reason":"…"}` with nothing changed.
    /// If it also has `"fatal":true`, the table is broken: drop it and load the last save.
    public func apply(seat: Int, action: String) throws -> String { try text("apply", seat, action) }

    /// Plays one computer move and returns the seat that moved, or -1 when nobody is on move.
    /// Throws if the seat on move is a person's. It can take a moment in Cribbage, so call it
    /// away from the main actor.
    @discardableResult
    public func botMove() throws -> Int { try number("botMove") }

    /// What the computer would do in a seat, as an action for `apply`, or "null" when it is not
    /// on move.
    public func decide(seat: Int) throws -> String { try text("decide", seat) }

    /// A review sentence or the status line, by its name in the game's `words.js`, such as "hand".
    public func say(_ which: String, seat: Int) throws -> String { try text("say", which, seat) }

    /// `{"cards":[…],"refusals":{"5H":"why not"},"bids":[…]}`: what a seat may do right now.
    public func legal(seat: Int) throws -> String { try text("legal", seat) }

    /// What one seat may see. Draw the screen from this, never from `save`.
    public func view(seat: Int) throws -> String { try text("view", seat) }

    /// `{"events":[…],"next":n}`: what one seat may hear after `since` (-1 for everything).
    /// A position belongs to one table; don't keep it for the next.
    public func events(seat: Int, since: Int) throws -> String { try text("events", seat, since) }

    /// Says something the whole table hears, such as that somebody left.
    public func note(_ words: String) throws { try call("note", words) }

    /// The written record of the last hand as JSON text, or "null" where the game has none.
    public func transcript(seat: Int) throws -> String { try text("transcript", seat) }

    // toInt32 and toString answer 0 and "undefined" for a missing value, which would read as
    // seat 0 and as text. A wrong kind of answer has to be an error.
    private func number(_ name: String, _ arguments: Any...) throws -> Int {
        let value = try invoke(name, arguments)
        guard value.isNumber else { throw Problem.script("\(name) answered \(value)") }
        return Int(value.toInt32())
    }

    private func text(_ name: String, _ arguments: Any...) throws -> String {
        let value = try invoke(name, arguments)
        guard value.isString, let text = value.toString() else { throw Problem.script("\(name) answered \(value)") }
        return text
    }

    @discardableResult
    private func call(_ name: String, _ arguments: Any...) throws -> JSValue {
        try invoke(name, arguments)
    }

    private func invoke(_ name: String, _ arguments: [Any]) throws -> JSValue {
        context.exception = nil
        let result = host.invokeMethod(name, withArguments: arguments)
        if let error = context.exception {
            context.exception = nil
            throw Problem.script("\(name): \(error)")
        }
        guard let result else { throw Problem.script("\(name) gave no answer") }
        return result
    }
}
