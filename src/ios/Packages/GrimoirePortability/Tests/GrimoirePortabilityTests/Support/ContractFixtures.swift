// The files every Grimoire platform's tests share, read from src/contracts/ in the repository.
// A `cases.json` is read strictly: a member the phone's runners do not know refuses the file, so
// none goes unchecked.
import Foundation

struct FixtureError: Error, CustomStringConvertible {
    let description: String
    init(_ description: String) { self.description = description }
}

/// One folder of fixtures with its `cases.json` and `catalog.json`.
protocol FixtureContract {
    static var folder: String { get }   // relative to src/contracts/
    static func generate(_ rule: String) throws -> Data
}

/// A case's file: a committed fixture, or one too large to commit that a rule builds.
enum ContractFile: Sendable, Equatable {
    case committed(String)
    case generated(String)

    init(_ value: Any?, in place: String) throws {
        if let path = value as? String {
            self = .committed(path)
        } else if let object = value as? [String: Any], object.count == 1, let rule = object["generate"] as? String {
            self = .generated(rule)
        } else {
            throw FixtureError("\(place): file is neither a path nor a generate rule")
        }
    }

    var path: String? {
        if case .committed(let path) = self { path } else { nil }
    }

    func data(in contract: any FixtureContract.Type) throws -> Data {
        switch self {
        case .committed(let path): try ContractFixtures.data("\(contract.folder)/\(path)")
        case .generated(let rule): try contract.generate(rule)
        }
    }
}

enum ContractFixtures {
    /// `src/contracts/`, found by walking up from this source file.
    static let root: URL = {
        var folder = URL(filePath: #filePath).deletingLastPathComponent()
        while folder.path() != "/" {
            let contracts = folder.appending(path: "src/contracts", directoryHint: .isDirectory)
            if FileManager.default.fileExists(atPath: contracts.path()) { return contracts }
            folder.deleteLastPathComponent()
        }
        fatalError("src/contracts was not found above \(#filePath)")
    }()

    /// The bytes of the file at `path`, relative to `src/contracts/`.
    static func data(_ path: String) throws -> Data {
        try Data(contentsOf: root.appending(path: path))
    }

    static func exists(_ path: String) -> Bool {
        FileManager.default.fileExists(atPath: root.appending(path: path).path())
    }

    // Strict JSON objects

    static func object(_ data: Data) throws -> [String: Any] {
        guard let object = try JSONSerialization.jsonObject(with: data) as? [String: Any] else {
            throw FixtureError("The top-level value is not an object")
        }
        return object
    }

    /// `value` as an object that has every required member and no member besides the named ones.
    @discardableResult
    static func object(
        _ value: Any?, requiring required: Set<String>, allowing optional: Set<String> = [], in place: String
    ) throws -> [String: Any] {
        guard let object = value as? [String: Any] else { throw FixtureError("\(place): not an object") }
        let names = Set(object.keys)
        let missing = required.subtracting(names).sorted(), unknown = names.subtracting(required).subtracting(optional).sorted()
        guard missing.isEmpty, unknown.isEmpty else {
            throw FixtureError("\(place): missing \(missing), unknown \(unknown)")
        }
        return object
    }

    static func objects(_ value: Any?, in place: String) throws -> [[String: Any]] {
        guard let objects = value as? [[String: Any]] else { throw FixtureError("\(place): not an array of objects") }
        return objects
    }

    static func decode<Value: Decodable>(_ type: Value.Type, from object: [String: Any]) throws -> Value {
        try JSONDecoder().decode(type, from: JSONSerialization.data(withJSONObject: object))
    }

    /// A case's `expect` with each member of its `ios` in place of the one of the same name. `ios`
    /// may name only `members` and `phoneOnly`; `expect` itself may not hold a `phoneOnly` one.
    static func applyingIOS(
        _ value: Any?, members: Set<String>, optional: Set<String> = [], phoneOnly: Set<String> = [], in place: String
    ) throws -> [String: Any] {
        var expect = try object(value, requiring: members, allowing: optional.union(["ios"]), in: "\(place): expect")
        guard let ios = expect.removeValue(forKey: "ios") else { return expect }
        let replacements = try object(
            ios, requiring: [], allowing: members.union(optional).union(phoneOnly), in: "\(place): expect.ios")
        return expect.merging(replacements) { _, replacement in replacement }
    }

    /// Whether the case's `platforms`, one or both of `web` and `ios`, include the phone.
    static func runsOnPhone(_ item: [String: Any], in place: String) throws -> Bool {
        guard let platforms = item["platforms"] as? [String], !platforms.isEmpty,
              Set(platforms).count == platforms.count, Set(platforms).isSubset(of: ["web", "ios"])
        else { throw FixtureError("\(place): platforms") }
        return platforms.contains("ios")
    }

    // The ManaBox text rules' vectors

    /// One vector of `manabox-csv/v1/name-keys.json`: the key the web's `DeckImportKeys` gives.
    struct KeyVector: Decodable, Sendable {
        enum Rule: String, Decodable, Sendable { case name, setCode = "set_code", collectorNumber = "collector_number" }
        let rule: Rule
        let input: String
        let key: String
    }

    static func keyVectors() throws -> [KeyVector] {
        struct File: Decodable { let keys: [KeyVector] }
        return try JSONDecoder().decode(File.self, from: data("manabox-csv/v1/name-keys.json")).keys
    }
}
