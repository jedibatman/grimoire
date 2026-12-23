// The files every Grimoire platform's tests share, read from src/contracts/ in the repository.
import Foundation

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
