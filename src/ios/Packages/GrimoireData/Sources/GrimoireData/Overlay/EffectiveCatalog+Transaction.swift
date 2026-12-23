// Effective finishes for a caller already inside a transaction on user.sqlite, which cannot wait
// for EffectiveCatalog's async reads (change add-ios-collection-portability, Decision 1).
import Foundation
import GRDB

extension EffectiveCatalog {
    /// The effective finishes of each print, given the bundled catalog's finishes for it: the
    /// overlay rows of those ids, read through `db`, override them as `prints(ids:)` says.
    public func availableFinishes(base: [UUID: [Finish]], in db: Database) throws -> [UUID: [Finish]] {
        var finishes = base
        for (id, overlay) in try PrintOverlay.fetch(db, ids: base.keys.map(Self.text), chunkSize: chunkSize) {
            if let overlay = Self.overriding(overlay, sourceDate: sourceDate) { finishes[id] = overlay.availableFinishes }
        }
        return finishes
    }
}
