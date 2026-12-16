// Add One on card detail (change add-ios-catalog-and-collection, Decisions 14, 16, and 17, and
// the spec's "Phone Owned Counts And Add One" and "Phone Exact Add Undo"): one copy of a print
// in its default finish, Near Mint, with no notes, then a toast with Undo under one key, so a
// later Add One replaces it and only the last Add One can be undone from a toast. Undo removes
// exactly the copy the add inserted, unless it changed since, and reports the outcome in the
// web's sentence.
import Foundation
import GrimoireCollection
import GrimoireData
import GrimoireEvents

@MainActor
final class AddOneModel {
    static let toastKey = "add-one"
    static let undoTitle = "Undo"

    private let appModel: AppModel

    init(appModel: AppModel) {
        self.appModel = appModel
    }

    /// Adds one copy of `print`, records copy_added, and shows the Add One toast with Undo; a
    /// refused or failed add shows "Couldn't add …" without an action in its place. Answers
    /// whether the copy was saved.
    @discardableResult
    func addOne(_ print: EffectivePrint) async -> Bool {
        guard let collection = appModel.collection else { return false }
        guard let result = try? await collection.add(AddCopiesRequest(identity: .print(print.id), source: .search)) else {
            appModel.toasts.show(CardDetailModel.addFailedMessage(print.base), key: Self.toastKey)
            return false
        }
        appModel.record(CopyAdded(source: .search, count: 1, result: result, condition: .nearMint))
        let base = print.base
        let copyIDs = result.addedCopyIDs
        appModel.toasts.show(
            CardDetailModel.addedMessage(count: 1, print: base, owned: result.printCopyCount ?? 1),
            key: Self.toastKey,
            action: ToastCenter.Action(title: Self.undoTitle) { [weak self] in
                Task { await self?.undo(copyIDs: copyIDs, print: base) }
            })
        return true
    }

    /// Undoes an Add One and shows its outcome; records `undo` when the undo answered.
    func undo(copyIDs: [UUID], print: CatalogPrint) async {
        let label = CardDetailModel.printLabel(print)
        guard let collection = appModel.collection else { return }
        do {
            let outcome = try await collection.undoAdd(copyIDs: copyIDs)
            appModel.record(Undo(source: .search, removed: outcome.removed, changed: outcome.changed, missing: outcome.missing))
            appModel.toasts.show(Self.undoMessage(outcome, label: label), key: Self.toastKey)
        } catch {
            appModel.toasts.show(Self.undoFailed(label: label), key: Self.toastKey)
        }
    }

    /// The web's sentence for an answered Undo of one copy, named `{name} ({SET} #{number})`.
    static func undoMessage(_ outcome: UndoOutcome, label: String) -> String {
        if outcome.removed > 0 { return "Removed the copy of \(label)." }
        if outcome.changed > 0 { return "The copy of \(label) was changed after it was added, so it was kept." }
        return "The copy of \(label) is no longer in your collection."
    }

    static func undoFailed(label: String) -> String {
        "The copy of \(label) could not be removed. Remove it from the collection."
    }
}
