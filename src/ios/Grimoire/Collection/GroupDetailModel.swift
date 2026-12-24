// Group detail's model (change add-ios-catalog-and-collection, Decisions 8, 13, 14, 16, 17,
// and 18): one group, addressed by one of its copies, with Edit Group, Edit Copy, Delete Group,
// Delete Copy, Choose Printing, and Add One More. Each committed change records copy_edited,
// copy_deleted, copy_added, or undo with source `collection`; a refused or failed one shows a
// toast without an action and records nothing. Add One More's toast offers Undo until the
// screen goes away. Edit Copy moves a copy out of the group; the screen goes on showing the
// copies left behind. Opening the group queues its print for a `view` refresh when this
// catalog holds it. An import can commit while a form, sheet, or confirmation is open: each keeps
// the group it opened on and changes only that one, and a refused one says so (change
// add-ios-collection-portability, Decision 18).
import Foundation
import GrimoireCollection
import GrimoireData
import GrimoireEvents
import Observation

@MainActor @Observable
final class GroupDetailModel {
    enum PendingDelete: Equatable {
        /// The group the confirmation names.
        case group(CollectionGroup)
        case copy(UUID)
    }

    /// The form or sheet over the screen, and the group it opened on.
    struct Form: Identifiable {
        enum Kind: Hashable {
            case editGroup
            case editCopy(UUID)
            case choosePrinting
        }

        let kind: Kind
        let group: CollectionGroup
        var id: Kind { kind }
    }

    enum SaveOutcome: Equatable {
        case saved
        /// Nothing was written; the same save may succeed later.
        case failed
        /// Nothing was written, because an import changed the copies. The form goes on from this group.
        case changed(CollectionGroup)
        /// No copy the form edits is left, and the form is closed.
        case gone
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
    private(set) var form: Form?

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
    /// answers after a newer one has started changes nothing. A form, sheet, or confirmation whose
    /// group or copy is gone closes with a toast.
    func load() async {
        guard lookup != nil else { return }
        readGeneration += 1
        let generation = readGeneration
        defer { loaded = true }
        do {
            let shown = [group, form?.group].compactMap(\.self).flatMap(\.copies).map(\.id)
            let found = try await firstGroup(holding: [addressedID] + shown)
            var isEditedCopyGone = false
            if found != nil, case let .editCopy(copyID) = form?.kind {
                isEditedCopyGone = try await firstGroup(holding: [copyID]) == nil
            }
            guard generation == readGeneration else { return }
            errorDetails = nil
            group = found
            if let found {
                addressedID = found.representativeID
                if isEditedCopyGone { close(saying: Self.copyGone) }
            } else {
                if let goneMessage { close(saying: goneMessage) }
                gone = true
            }
        } catch {
            guard generation == readGeneration else { return }
            errorDetails = String(describing: error)
        }
    }

    /// The group of the first of `copyIDs` still in the collection, addressed by that copy.
    private func firstGroup(holding copyIDs: [UUID]) async throws -> CollectionGroup? {
        var tried: Set<UUID> = []
        for id in copyIDs where tried.insert(id).inserted {
            if let found = try await lookup?(id) { return found }
        }
        return nil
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

    // MARK: Forms

    /// Opens a form or sheet on the group as the screen shows it now.
    func openForm(_ kind: Form.Kind) {
        guard let group else { return }
        form = Form(kind: kind, group: group)
    }

    func closeForm() { form = nil }

    /// Closes what is open over the screen, with a toast that says why.
    private func close(saying message: String) {
        form = nil
        pendingDelete = nil
        appModel.toasts.show(message, key: Self.toastKey)
    }

    /// What to say when what is open closes because the group is gone; nil when nothing is open.
    private var goneMessage: String? {
        if case let .group(shown) = pendingDelete { return Self.groupGone(shown) }
        guard let form else { return pendingDelete == nil ? nil : Self.copyGone }
        if case .editCopy = form.kind { return Self.copyGone }
        return Self.groupGone(form.group)
    }

    // MARK: Edits

    /// Edit Group: applies `changes` to every copy of `shown`, the group the form shows, unless
    /// its copies or print have changed since. With no changes it writes and records nothing.
    func saveGroup(_ changes: GroupChanges, shown: CollectionGroup) async -> SaveOutcome {
        await saveGroup(changes, shown: shown, changedMessage: Self.groupChanged)
    }

    /// Choose Printing: gives `shown`, the group the sheet opened on, a print, keeping its finish
    /// when the print offers it. Answers whether the sheet is done: only a failed save keeps it open.
    func choosePrinting(_ printID: UUID, shown: CollectionGroup) async -> Bool {
        await saveGroup(GroupChanges(printID: printID), shown: shown, changedMessage: Self.printingNotChanged) != .failed
    }

    private func saveGroup(
        _ changes: GroupChanges, shown: CollectionGroup, changedMessage: String
    ) async -> SaveOutcome {
        guard changes != GroupChanges() else { return .saved }
        guard let collection = appModel.collection else { return .failed }
        do {
            let new = try await collection.updateGroup(
                addressedCopyID: shown.representativeID, changes, expecting: ShownCopies(shown))
            // An import may have changed the finish, condition, or notes too, which is no edit.
            let finishChanged = (changes.finish != nil || changes.printID != nil) && new.finish != shown.finish
            // The copies the edit changed, not the group they may have merged into.
            let copyCount = changes.copies ?? shown.copyCount
            appModel.record(CopyEdited(
                scope: .group, source: .collection, copyCount: copyCount, quantityDelta: copyCount - shown.copyCount,
                printChanged: new.catalogPrintID != shown.catalogPrintID, finishChanged: finishChanged,
                conditionChanged: changes.condition != nil, notesChanged: changes.notes != nil))
            addressedID = new.representativeID
            group = new
            return .saved
        } catch CollectionError.groupChanged, CollectionError.notFound,
                CollectionError.finishNotOffered where changes.finish == nil {
            return await refused(
                [shown.representativeID] + shown.copies.map(\.id), changed: changedMessage,
                gone: Self.groupGone(shown), failed: Self.saveFailed(shown))
        } catch {
            appModel.toasts.show(Self.saveFailed(shown), key: Self.toastKey)
            return .failed
        }
    }

    /// Edit Copy: applies `changes` to one copy, which leaves the group, unless its print is no
    /// longer that of `shown`, the group the form shows. With no changes it writes and records
    /// nothing.
    func saveCopy(_ copyID: UUID, _ changes: CopyChanges, shown: CollectionGroup) async -> SaveOutcome {
        guard changes != CopyChanges() else { return .saved }
        guard let collection = appModel.collection else { return .failed }
        do {
            let new = try await collection.updateCopy(
                copyID: copyID, changes, expecting: ShownCopies(copyIDs: [copyID], catalogPrintID: shown.catalogPrintID))
            let finishChanged = (changes.finish != nil || changes.printID != nil) && new.finish != shown.finish
            appModel.record(CopyEdited(
                scope: .copy, source: .collection, copyCount: 1, quantityDelta: 0,
                printChanged: new.catalogPrintID != shown.catalogPrintID, finishChanged: finishChanged,
                conditionChanged: changes.condition != nil, notesChanged: changes.notes != nil))
            if copyID == addressedID, let other = group?.copies.first(where: { $0.id != copyID }) {
                addressedID = other.id
            }
            await load()
            return .saved
        } catch CollectionError.groupChanged, CollectionError.notFound,
                CollectionError.finishNotOffered where changes.finish == nil {
            return await refused(
                [copyID], changed: Self.copyChanged, gone: Self.copyGone, failed: Self.saveFailed(shown))
        } catch {
            appModel.toasts.show(Self.saveFailed(shown), key: Self.toastKey)
            return .failed
        }
    }

    /// Tells the owner why nothing was written to `copyIDs`: an import changed them, or none is
    /// left. A finish that their print lacks and the owner did not choose is such a change: the
    /// form then asks for one. The group is read again through the first of them that is, since an
    /// import can move a copy to another group than the one on the screen.
    private func refused(_ copyIDs: [UUID], changed: String, gone: String, failed: String) async -> SaveOutcome {
        do {
            let now = try await firstGroup(holding: copyIDs)
            if now == nil {
                close(saying: gone)
            } else {
                appModel.toasts.show(changed, key: Self.toastKey)
            }
            await load()
            return now.map(SaveOutcome.changed) ?? .gone
        } catch {
            appModel.toasts.show(failed, key: Self.toastKey)
            return .failed
        }
    }

    // MARK: Deletes

    func requestDeleteGroup() { pendingDelete = group.map(PendingDelete.group) }
    func requestDeleteCopy(_ copyID: UUID) { pendingDelete = .copy(copyID) }
    func cancelDelete() { pendingDelete = nil }

    /// "Delete {n} Copies Of {name}?", "Delete 1 Copy Of {name}?", or "Delete This Copy?".
    var deleteTitle: String? {
        switch pendingDelete {
        case nil:
            return nil
        case let .group(group):
            return group.copyCount == 1
                ? "Delete 1 Copy Of \(group.name)?" : "Delete \(countText(group.copyCount)) Copies Of \(group.name)?"
        case .copy:
            return "Delete This Copy?"
        }
    }

    var deleteMessage: String? {
        guard let pendingDelete else { return nil }
        if case let .group(group) = pendingDelete, group.copyCount > 1 {
            return "This removes them from your collection. It can't be undone."
        }
        return "This removes it from your collection. It can't be undone."
    }

    /// Deletes `pending`, the delete the confirmation showed. The alert's action passes it in,
    /// since the alert clears `pendingDelete` as it closes, before the action's task runs.
    /// A group is deleted only while it is the one the confirmation named. Answers whether it deleted.
    func confirmDelete(_ pending: PendingDelete) async -> Bool {
        pendingDelete = nil
        guard let collection = appModel.collection else { return false }
        switch pending {
        case let .group(shown):
            do {
                let removed = try await collection.deleteGroup(
                    addressedCopyID: shown.representativeID, expecting: ShownCopies(shown))
                appModel.record(CopyDeleted(scope: .group, source: .collection, copyCount: removed))
                group = nil
                gone = true
                return true
            } catch CollectionError.groupChanged, CollectionError.notFound {
                _ = await refused(
                    [shown.representativeID] + shown.copies.map(\.id), changed: Self.nothingDeleted,
                    gone: Self.groupGone(shown), failed: Self.deleteFailed(shown))
                return false
            } catch {
                appModel.toasts.show(Self.deleteFailed(shown), key: Self.toastKey)
                return false
            }
        case let .copy(copyID):
            guard let old = group else { return false }
            do {
                try await collection.deleteCopy(copyID: copyID)
                appModel.record(CopyDeleted(scope: .copy, source: .collection, copyCount: 1))
                if copyID == addressedID, let other = old.copies.first(where: { $0.id != copyID }) {
                    addressedID = other.id
                }
                await load()
                return true
            } catch CollectionError.notFound {
                close(saying: Self.copyGone)
                await load()
                return false
            } catch {
                appModel.toasts.show(Self.deleteFailed(old), key: Self.toastKey)
                return false
            }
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

    static func deleteFailed(_ group: CollectionGroup) -> String {
        "Couldn't delete \(group.name). Try again."
    }

    static let groupChanged = "This group changed while you were editing. Check it, then save again."
    static let copyChanged = "This copy changed while you were editing. Check it, then save again."
    static let printingNotChanged = "This group changed, so its printing didn't. Check it, then choose again."
    static let nothingDeleted = "This group changed, so nothing was deleted. Check it, then delete it again."
    static let copyGone = "This copy is no longer in your collection."

    static func groupGone(_ group: CollectionGroup) -> String {
        "\(group.name) is no longer in your collection."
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
/// keeps the finish as written. The form's changes are those from the group it opened with, or
/// took after a refused save.
struct EditDraft: Equatable {
    static let notesLimit = 255
    static let copyRange = 1...5_000

    private(set) var group: CollectionGroup
    private(set) var chosenPrint: EffectivePrint?
    var finish: Finish?
    /// The finish the form's printing does not offer, while no other is chosen.
    private var clearedFinish: Finish?
    var condition: Condition
    var notes: String
    var copies: Int

    init(group: CollectionGroup) {
        self.group = group
        condition = group.condition
        notes = group.notes ?? ""
        copies = group.copyCount
        setFinish(group.finish)
    }

    /// Goes on from `now`, the group as an import left it: shows its copy count and its values
    /// in the fields the owner did not change, and keeps the others.
    mutating func take(_ now: CollectionGroup) {
        let typed = self
        let changes = copyChanges
        self = EditDraft(group: now)
        chosenPrint = typed.chosenPrint
        if changes.condition != nil { condition = typed.condition }
        if changes.notes != nil { notes = typed.notes }
        let wanted = typed.finish ?? typed.clearedFinish
        setFinish(wanted.flatMap { $0 == typed.group.finish ? nil : $0 } ?? now.finish)
    }

    /// Selects `wanted`, or clears the finish when the form's printing does not offer it.
    private mutating func setFinish(_ wanted: Finish) {
        let isOffered = finishOptions.contains(wanted)
        finish = isOffered ? wanted : nil
        clearedFinish = isOffered ? nil : wanted
    }

    private var state: GroupPrintState { group.printState }

    /// The print the copies will have: the one chosen, else the group's own in this catalog.
    var print: EffectivePrint? { chosenPrint ?? (state == .inCatalog ? group.print : nil) }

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
            return [group.finish]
        }
        if group.finish == .unknown { options.insert(.unknown, at: 0) }
        return options
    }

    /// "{SET} #{number} no longer has a {Finish} finish. Choose another finish." while the
    /// form's printing does not offer the finish the form had and no other finish is chosen.
    @MainActor var finishNotice: String? {
        guard finish == nil, let clearedFinish else { return nil }
        let printing = print?.base.title ?? CollectionModel.printText(group) ?? group.name
        return "\(printing) no longer has a \(clearedFinish.label) finish. Choose another finish."
    }

    var canSave: Bool {
        finish != nil && Self.copyRange.contains(copies) && !(state == .noPrint && chosenPrint == nil)
    }

    /// Chooses `print`, keeping the finish when it offers it (or `unknown`), else its default.
    mutating func choose(_ print: EffectivePrint) {
        chosenPrint = print
        if group.finish == .unknown, finish == .unknown { return }
        if let finish, print.offers(finish) { return }
        finish = print.defaultFinish
    }

    /// The notes as saved: trimmed, and none when blank.
    private var normalizedNotes: String? {
        let trimmed = notes.trimmingCharacters(in: .whitespacesAndNewlines)
        return trimmed.isEmpty ? nil : trimmed
    }

    /// The fields that differ from the group's.
    var groupChanges: GroupChanges {
        let copy = copyChanges
        return GroupChanges(
            printID: copy.printID, finish: copy.finish, condition: copy.condition, notes: copy.notes,
            copies: copies == group.copyCount ? nil : copies)
    }

    var copyChanges: CopyChanges {
        let printID = chosenPrint.flatMap { $0.id == group.catalogPrintID ? nil : $0.id }
        let finish = finish.flatMap { $0 == group.finish ? nil : $0 }
        // A stored note can have ends that the form trims, which is no edit of the owner's.
        let isNoteEdited = notes != group.notes ?? "" && normalizedNotes != group.notes
        return CopyChanges(
            printID: printID, finish: finish, condition: condition == group.condition ? nil : condition,
            notes: isNoteEdited ? .some(normalizedNotes) : nil)
    }
}
