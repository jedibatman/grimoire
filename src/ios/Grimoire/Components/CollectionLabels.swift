// Labels and event values shared by the Search and Collection tabs (change
// add-ios-catalog-and-collection, Global Constraints, "App Strings" and the Event Table): the
// finish and condition labels, the en-US number style, and the copy_added event for an add
// that committed.
import Foundation
import GrimoireCollection
import GrimoireData
import GrimoireEvents

/// `value` with en-US grouping: `1,234`.
func countText(_ value: Int) -> String {
    value.formatted(.number.locale(Locale(identifier: "en_US")))
}

extension CopyAdded {
    /// The event for an add that committed.
    init(source: Source, count: Int, result: AddCopiesResult, condition: GrimoireData.Condition) {
        self.init(
            source: source, count: count, finish: Finish(rawValue: result.finish.rawValue) ?? .nonfoil,
            condition: Condition(rawValue: condition.rawValue) ?? .nearMint, finishFellBack: result.finishFellBack)
    }
}

extension Finish {
    /// "Nonfoil", "Foil", "Etched", or "Unknown".
    var label: String {
        switch self {
        case .nonfoil: "Nonfoil"
        case .foil: "Foil"
        case .etched: "Etched"
        case .unknown: "Unknown"
        }
    }
}

extension Condition {
    /// The condition's label: "Mint", "Near Mint", and so on.
    var label: String {
        switch self {
        case .mint: "Mint"
        case .nearMint: "Near Mint"
        case .lightPlayed: "Light Played"
        case .moderatelyPlayed: "Moderately Played"
        case .heavilyPlayed: "Heavily Played"
        case .damaged: "Damaged"
        }
    }
}

extension CatalogPrint {
    /// `{SET} #{number}`, as every add, Undo, and Quick Add string names a print.
    var title: String { "\(TextCase.upper(setCode)) #\(collectorNumber)" }
}
