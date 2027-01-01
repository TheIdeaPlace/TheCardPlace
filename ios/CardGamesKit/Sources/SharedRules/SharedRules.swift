import Foundation
import JavaScriptCore

/// One table of one game, run by the shared JavaScript rules (`web/<game>/js`),
/// the same files the browser, the online rooms and the Windows app run.
/// Everything in and out is JSON, exactly what `web/shared/js/host.js` describes.
///
/// Use one instance from one thread at a time.
public final class SharedRules {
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
    public init(game: String, scripts: URL, seed: UInt32? = nil) throws {
        guard let context = JSContext() else { throw Problem.script("no JavaScript context") }
        self.context = context
        for file in ["cards", "game", "ai", "view"].map({ "\(game)/js/\($0).js" }) + ["shared/js/host.js"] {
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
            let next: @convention(block) () -> Double = { Double.random(in: 0..<1) }
            try call("useRandom", JSValue(object: next, in: context) as Any)
        }
    }

    /// Makes the table, without dealing. Occupants are "human", "bot" or "away", one per seat.
    public func create(config: String, occupants: String? = nil) throws {
        try call("create", config, occupants ?? NSNull())
    }

    public func save() throws -> String { try call("save").toString() }
    public func load(_ json: String) throws { try call("load", json) }

    /// The seat that must act, or -1 for nobody.
    public func seatToAct() throws -> Int { Int(try call("seatToAct").toInt32()) }
    public func canDeal() throws -> Bool { try call("canDeal").toBool() }

    /// The engine's answer: `{"ok":true}`, or `{"ok":false,"reason":"…"}` with nothing changed.
    public func apply(seat: Int, action: String) throws -> String { try call("apply", seat, action).toString() }

    /// Plays one computer move and returns the seat that moved.
    @discardableResult
    public func botMove() throws -> Int { Int(try call("botMove").toInt32()) }

    /// What one seat may see.
    public func view(seat: Int) throws -> String { try call("view", seat).toString() }

    /// `{"events":[…],"next":n}`: what one seat may hear after `since` (-1 for everything).
    public func events(seat: Int, since: Int) throws -> String { try call("events", seat, since).toString() }

    @discardableResult
    private func call(_ name: String, _ arguments: Any...) throws -> JSValue {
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
