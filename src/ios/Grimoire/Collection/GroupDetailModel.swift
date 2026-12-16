// Group detail's model (change add-ios-catalog-and-collection, Decisions 8, 13, 14, 16, 17,
// and 18): one group, addressed by one of its copies, with Edit Group, Edit Copy, Delete Group,
// Delete Copy, Choose Printing, and Add One More. Each committed change records copy_edited,
// copy_deleted, copy_added, or undo with source `collection`; a refused or failed one shows a
// toast without an action and records nothing. Add One More's toast offers Undo until the
// screen goes away. Edit Copy moves a copy out of the group; the screen goes on showing the
// copies left behind. Opening the group queues its print for a `view` refresh when this
// catalog holds it.
import Foundation
import GrimoireCollection
import GrimoireData
import GrimoireEvents
import Observation

@MainActor @Observable
final class GroupDetailModel {
    enum PendingDelete: Equatable {
        case group
        case copy(UUID)
    }

    static let toastKey = "group-detail"
    /// How long after the last commit the screen reads the group again.
    static let changeDebounce: Duration = .milliseconds(100)
    static let undoTitle = "Undo"

    private(set) var group: CollectionGroup?
    private(set) var loaded = false
    /// The group no longer exists: every copy was deleted.
    private(set) var gone = false
    private(set) var pendingDelete: PendingDelete?

    /// The copy that addresses the group: the one the screen was opened for, or, once that copy
    /// leaves, another copy of the group.
    @ObservationIgnored private var addressedID: UUID
    /// The refresh opening the group queued, so a test can await it.
    @ObservationIgnored private(set) var refreshWork: Task<Void, Never>?
    @ObservationIgnored private var opened = false
    @ObservationIgnored private let appModel: AppModel
    @ObservationIgnored private let lookup: GroupLookup?
    @ObservationIgnored private let sleep: @Sendable (Duration) async throws -> Void
    /// Raised at the start of each read, so a read that answers after a newer one changes nothing.
    @ObservationIgnored private var readGeneration = 0
    @ObservationIgnored private var pendingRead: Task<Void, Never>?
    private(set) var errorDetails: String?

    typealias GroupLookup = @Sendable (UUID) async throws -> CollectionGroup?

    init(
        appModel: AppModel, copyID: UUID,
        sleep: @escaping @Sendable (Duration) async throws -> Void = { try await Task.sleep(for: $0) },
        group: GroupLookup? = nil
    ) {
        self.appModel = appModel
        self.sleep = sleep
        addressedID = copyID
        if let group {
            lookup = group
        } else if let collection = appModel.collection {
            lookup = { id in try await collection.group(containing: id) }
        } else {
            lookup = nil
        }
    }

    /// Loads the group once, then queues its print for a `view` refresh when this catalog
    /// holds it: never for a group with no print or one this catalog lacks. Later calls do
    /// nothing.
    func open() async {
        guard !opened else { return }
        opened = true
        await load()
        guard let group, group.printState == .inCatalog, let printID = group.catalogPrintID,
              let refresher = appModel.refresher
        else { return }
        refreshWork = Task { await refresher.refresh(printIDs: [printID], trigger: .view) }
    }

    /// Reads the group again; when the addressed copy is gone, another copy shown before
    /// addresses it, and when every copy is gone, the screen is `gone`. A read that fails is
    /// not a missing copy: it sets `errorDetails`, and the screen offers Try Again. A read that
    /// answers after a newer one has started changes nothing.
    func load() async {
        guard let lookup else { return }
        readGeneration += 1
        let generation = readGeneration
        defer { loaded = true }
        let candidates = [addressedID] + (group?.copies.map(\.id).filter { $0 != addressedID } ?? [])
        for id in candidates {
            let found: CollectionGroup?
            do {
                found = try await lookup(id)
            } catch {
                guard generation == readGeneration else { return }
                errorDetails = String(describing: error)
                return
            }
            guard generation == readGeneration else { return }
            guard let found else { continue }
            addressedID = id
            group = found
            errorDetails = nil
            return
        }
        group = nil
        errorDetails = nil
        gone = true
    }

    /// Reads the group again 100 ms after the last commit, until the view goes away.
    func observeChanges() async {
        guard let collection = appModel.collection else { return }
        for await _ in collection.changes() {
            guard !gone else { break }
            pendingRead?.cancel()
            let sleep = sleep
            pendingRead = Task { [weak self] in
                do { try await sleep(Self.changeDebounce) } catch { return }
                guard let self, !self.gone else { return }
                await self.load()
            }
        }
        pendingRead?.cancel()
    }

    // MARK: Edits

    /// Edit Group: applies `changes` to every copy. Answers whether it saved; with no changes it
    /// writes and records nothing and answers true.
    func saveGroup(_ changes: GroupChanges) async -> Bool {
        guard changes != GroupChanges() else { return true }
        guard let collection = appModel.collection, let old = group else { return false }
        do {
            let new = try await collection.updateGroup(addressedCopyID: addressedID, changes)
            // The copies the edit changed, not the group they may have merged into.
            let copyCount = changes.copies ?? old.copyCount
            appModel.record(CopyEdited(
                scope: .group, source: .collection, copyCount: copyCount, quantityDelta: copyCount - old.copyCount,
                printChanged: new.catalogPrintID != old.catalogPrintID, finishChanged: new.finish != old.finish,
                conditionChanged: new.condition != old.condition, notesChanged: new.notes != old.notes))
            group = new
            return true
        } catch {
            appModel.toasts.show(Self.saveFailed(old), key: Self.toastKey)
            return false
        }
    }

    /// Choose Printing: gives the group a print, keeping its finish when the print offers it.
    func choosePrinting(_ printID: UUID) async -> Bool {
        await saveGroup(GroupChanges(printID: printID))
    }

    /// Edit Copy: applies `changes` to one copy, which leaves the group. Answers whether it saved;
    /// with no changes it writes and records nothing and answers true.
    func saveCopy(_ copyID: UUID, _ changes: CopyChanges) async -> Bool {
        guard changes != CopyChanges() else { return true }
        guard let collection = appModel.collection, let old = group else { return false }
        do {
            let new = try await collection.updateCopy(copyID: copyID, changes)
            appModel.record(CopyEdited(
                scope: .copy, source: .collection, copyCount: 1, quantityDelta: 0,
                printChanged: new.catalogPrintID != old.catalogPrintID, finishChanged: new.finish != old.finish,
                conditionChanged: new.condition != old.condition, notesChanged: new.notes != old.notes))
            if copyID == addressedID, let other = old.copies.first(where: { $0.id != copyID }) {
                addressedID = other.id
            }
            await load()
            return true
        } catch {
            appModel.toasts.show(Self.saveFailed(old), key: Self.toastKey)
            return false
        }
    }

    // MARK: Deletes

    func requestDeleteGroup() { pendingDelete = .group }
    func requestDeleteCopy(_ copyID: UUID) { pendingDelete = .copy(copyID) }
    func cancelDelete() { pendingDelete = nil }

    /// "Delete {n} Copies Of {name}?", "Delete 1 Copy Of {name}?", or "Delete This Copy?".
    var deleteTitle: String? {
        guard let pendingDelete, let group else { return nil }
        switch pendingDelete {
        case .group:
            return group.copyCount == 1
                ? "Delete 1 Copy Of \(group.name)?" : "Delete \(countText(group.copyCount)) Copies Of \(group.name)?"
        case .copy:
            return "Delete This Copy?"
        }
    }

    var deleteMessage: String? {
        guard let pendingDelete, let group else { return nil }
        if case .group = pendingDelete, group.copyCount > 1 {
            return "This removes them from your collection. It can't be undone."
        }
        return "This removes it from your collection. It can't be undone."
    }

    /// Deletes `pending`, the delete the confirmation showed. The alert's action passes it in,
    /// since the alert clears `pendingDelete` as it closes, before the action's task runs.
    /// Answers whether it deleted.
    func confirmDelete(_ pending: PendingDelete) async -> Bool {
        pendingDelete = nil
        guard let collection = appModel.collection, let old = group else { return false }
        do {
            switch pending {
            case .group:
                let removed = try await collection.deleteGroup(addressedCopyID: addressedID)
                appModel.record(CopyDeleted(scope: .group, source: .collection, copyCount: removed))
                group = nil
                gone = true
            case let .copy(copyID):
                try await collection.deleteCopy(copyID: copyID)
                appModel.record(CopyDeleted(scope: .copy, source: .collection, copyCount: 1))
                if copyID == addressedID, let other = old.copies.first(where: { $0.id != copyID }) {
                    addressedID = other.id
                }
                await load()
            }
            return true
        } catch {
            appModel.toasts.show("Couldn't delete \(old.name). Try again.", key: Self.toastKey)
            return false
        }
    }

    // MARK: Add One More

    /// Add One More is hidden on a group whose finish is `unknown`, on an MTG group with no
    /// print or one this catalog lacks, on a print that no longer offers the group's finish,
    /// and while the catalog is unavailable: each add would be refused.
    var canAddOneMore: Bool {
        guard appModel.collection != nil, appModel.effectiveCatalog?.isCatalogAvailable == true, let group,
              group.finish != .unknown
        else { return false }
        guard group.game == "mtg" else { return true }
        guard group.printState == .inCatalog, let print = group.print else { return false }
        return print.offers(group.finish)
    }

    /// Adds one copy with the group's exact identity, then shows the toast with Undo.
    func addOneMore() async {
        guard let collection = appModel.collection, let group else { return }
        let label = CollectionModel.groupLabel(group)
        do {
            let result = try await collection.add(AddCopiesRequest(identity: .sameAs(copyID: addressedID), source: .collection))
            appModel.record(CopyAdded(source: .collection, count: 1, result: result, condition: group.condition))
            let copyIDs = result.addedCopyIDs
            appModel.toasts.show(
                "Added 1 \(label). This group now has \(countText(result.group.copyCount)).",
                key: Self.toastKey,
                action: ToastCenter.Action(title: Self.undoTitle) { [weak self] in
                    Task { await self?.undo(copyIDs: copyIDs, label: label) }
                })
            await load()
        } catch {
            appModel.toasts.show("Couldn't add \(label). Try again.", key: Self.toastKey)
        }
    }

    /// Undoes an Add One More and shows its outcome; records `undo` when the undo answered.
    func undo(copyIDs: [UUID], label: String) async {
        guard let collection = appModel.collection else { return }
        do {
            let outcome = try await collection.undoAdd(copyIDs: copyIDs)
            appModel.record(Undo(source: .collection, removed: outcome.removed, changed: outcome.changed, missing: outcome.missing))
            appModel.toasts.show(AddOneModel.undoMessage(outcome, label: label), key: Self.toastKey)
        } catch {
            appModel.toasts.show(AddOneModel.undoFailed(label: label), key: Self.toastKey)
        }
        await load()
    }

    // MARK: Presentation

    static func saveFailed(_ group: CollectionGroup) -> String {
        "Couldn't save the changes to \(group.name). Try again."
    }

    /// "Added {date}", in the medium style of en-US.
    static func addedText(_ copy: Copy, timeZone: TimeZone = .current) -> String {
        "Added \(copy.insertedAt.formatted(CardDetailModel.dateStyle(timeZone: timeZone)))"
    }

    /// The date in the medium style of en-US.
    static func dateText(_ date: Date, timeZone: TimeZone = .current) -> String {
        date.formatted(CardDetailModel.dateStyle(timeZone: timeZone))
    }
}

/// The Edit Group and Edit Copy form's values (Decision 13): a print chosen to replace the
/// group's, a finish from the print's own (nil while a finish the print no longer offers has
/// not been replaced), a condition, notes, and for a group a copy count. A group with no print
/// saves only once a print is chosen; a print this catalog lacks, or an unavailable catalog,
/// keeps the finish as written.
struct EditDraft: Equatable {
    static let notesLimit = 255
    static let copyRange = 1...5_000

    let state: GroupPrintState
    let storedFinish: Finish
    let groupPrint: EffectivePrint?
    private(set) var chosenPrint: EffectivePrint?
    var finish: Finish?
    var condition: Condition
    var notes: String
    var copies: Int

    init(group: CollectionGroup) {
        state = group.printState
        storedFinish = group.finish
        groupPrint = group.printState == .inCatalog ? group.print : nil
        condition = group.condition
        notes = group.notes ?? ""
        copies = group.copyCount
        if let print = groupPrint, group.finish != .unknown, !print.offers(group.finish) {
            finish = nil
        } else {
            finish = group.finish
        }
    }

    /// The print the copies will have: the one chosen, else the group's own in this catalog.
    var print: EffectivePrint? { chosenPrint ?? groupPrint }

    /// Whether the form may choose a print: not while the catalog is unavailable, and not for a
    /// game other than MTG.
    var canChoosePrint: Bool { state != .catalogUnavailable && state != .manual }

    /// The finishes the picker offers: the print's (any concrete finish when it declares none),
    /// with `unknown` while the group keeps it; without a print in this catalog, the stored
    /// finish alone, except for a game other than MTG.
    var finishOptions: [Finish] {
        let concrete: [Finish] = [.nonfoil, .foil, .etched]
        var options: [Finish]
        if let print {
            options = print.availableFinishes.isEmpty ? concrete : print.availableFinishes
        } else if state == .manual {
            options = concrete
        } else {
            return [storedFinish]
        }
        if storedFinish == .unknown { options.insert(.unknown, at: 0) }
        return options
    }

    /// "{SET} #{number} no longer has a {Finish} finish. Choose another finish." while the
    /// group's print does not offer its stored finish and no other finish is chosen.
    var finishNotice: String? {
        guard finish == nil, let print else { return nil }
        return "\(print.base.title) no longer has a \(storedFinish.label) finish. Choose another finish."
    }

    var canSave: Bool {
        finish != nil && Self.copyRange.contains(copies) && !(state == .noPrint && chosenPrint == nil)
    }

    /// Chooses `print`, keeping the finish when it offers it (or `unknown`), else its default.
    mutating func choose(_ print: EffectivePrint) {
        chosenPrint = print
        if storedFinish == .unknown, finish == .unknown { return }
        if let finish, print.offers(finish) { return }
        finish = print.defaultFinish
    }

    /// The notes as saved: trimmed, and none when blank.
    private var normalizedNotes: String? {
        let trimmed = notes.trimmingCharacters(in: .whitespacesAndNewlines)
        return trimmed.isEmpty ? nil : trimmed
    }

    /// The fields that differ from `group`'s.
    func groupChanges(from group: CollectionGroup) -> GroupChanges {
        let copy = copyChanges(from: group)
        return GroupChanges(
            printID: copy.printID, finish: copy.finish, condition: copy.condition, notes: copy.notes,
            copies: copies == group.copyCount ? nil : copies)
    }

    func copyChanges(from group: CollectionGroup) -> CopyChanges {
        let printID = chosenPrint.flatMap { $0.id == group.catalogPrintID ? nil : $0.id }
        let finish = finish.flatMap { $0 == group.finish ? nil : $0 }
        let notes = normalizedNotes
        return CopyChanges(
            printID: printID, finish: finish, condition: condition == group.condition ? nil : condition,
            notes: notes == group.notes ? nil : .some(notes))
    }
}
