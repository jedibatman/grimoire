// The shared ManaBox CSV cases (design, "src/contracts/manabox-csv/v1/"), as the phone runs them.
import Foundation
import Testing

struct ManaBoxContract: FixtureContract, Sendable {
    static let folder = "manabox-csv/v1"

    let cases: [ManaBoxCase]

    var phoneCases: [ManaBoxCase] { cases.filter(\.runsOnPhone) }

    static func load() throws -> ManaBoxContract {
        let file = try ContractFixtures.object(
            ContractFixtures.object(ContractFixtures.data("\(folder)/cases.json")),
            requiring: ["fixtures", "version", "cases"], in: folder)
        guard file["fixtures"] as? String == "grimoire-manabox-csv-cases", file["version"] as? Int == 1 else {
            throw FixtureError("\(folder): header")
        }
        return ManaBoxContract(cases: try ContractFixtures.objects(file["cases"], in: folder).map(ManaBoxCase.read))
    }

    /// `file-too-large`: a header and one valid row whose name is padded with spaces to 2,097,153
    /// bytes. `too-many-rows`: the header and 10,001 of that row unpadded.
    static func generate(_ rule: String) throws -> Data {
        let header = Data("Name,Set code,Collector number,Foil,Quantity,Scryfall ID\n".utf8)
        let name = Data("Lightning Bolt".utf8)
        let rest = Data(",STA,105,normal,1,b14fae63-2e82-49c1-8e62-d84a65f27479\n".utf8)
        switch rule {
        case "file-too-large":
            return header + name + Data(repeating: 0x20, count: 2_097_153 - header.count - name.count - rest.count) + rest
        case "too-many-rows":
            return header + Data(repeatElement(name + rest, count: 10_001).joined())
        default:
            throw FixtureError("Unknown generate rule \(rule)")
        }
    }
}

struct ExpectedManaBoxRow: Decodable, Sendable, Equatable {
    let line: Int
    let status: String
    let printId: String?   // absent for a skipped row
    let setCode, collectorNumber, finish, condition: String?
    let copies: Int?
}

struct ExpectedManaBoxIssue: Decodable, Sendable, Equatable {
    let severity, code: String
    let line: Int?
    let details: [String: String]
}

struct ExpectedManaBoxTotals: Decodable, Sendable, Equatable {
    let rowsRead, importableRows, skippedRows, copiesToAdd, groups: Int
}

/// `expect` with the members of `expect.ios` applied.
struct ManaBoxExpectation: Decodable, Sendable {
    let complete: Bool
    let fileIssue: String?
    let rows: [ExpectedManaBoxRow]
    let issues: [ExpectedManaBoxIssue]
    let totals: ExpectedManaBoxTotals
}

struct ManaBoxCase: Sendable, CustomTestStringConvertible {
    let name: String
    let runsOnPhone: Bool
    let file: ContractFile
    let expect: ManaBoxExpectation

    var testDescription: String { name }

    static func read(_ value: [String: Any]) throws -> ManaBoxCase {
        let name = value["name"] as? String ?? "a case without a name"
        let item = try ContractFixtures.object(
            value, requiring: ["name", "description", "platforms", "catalog", "file", "expect"], in: name)
        let merged = try ContractFixtures.applyingIOS(
            item["expect"], members: ["complete", "fileIssue", "rows", "issues", "totals"], in: name)
        for row in try ContractFixtures.objects(merged["rows"], in: "\(name): rows") {
            try ContractFixtures.object(
                row, requiring: ["line", "status", "setCode", "collectorNumber", "finish", "condition", "copies"],
                allowing: ["printId"], in: "\(name): row")
        }
        for issue in try ContractFixtures.objects(merged["issues"], in: "\(name): issues") {
            try ContractFixtures.object(issue, requiring: ["severity", "code", "line", "details"], in: "\(name): issue")
        }
        try ContractFixtures.object(
            merged["totals"], requiring: ["rowsRead", "importableRows", "skippedRows", "copiesToAdd", "groups"], in: "\(name): totals")
        let runsOnPhone = try ContractFixtures.runsOnPhone(item, in: name)
        if runsOnPhone, item["catalog"] as? String != "catalog.json" {
            throw FixtureError("\(name): a phone case has no catalog")
        }
        return ManaBoxCase(
            name: name, runsOnPhone: runsOnPhone, file: try ContractFile(item["file"], in: name),
            expect: try ContractFixtures.decode(ManaBoxExpectation.self, from: merged))
    }
}
