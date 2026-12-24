// The backup file type that this app exports in Config/Grimoire-Info.plist (design, Decision 11).
import GrimoirePortability
import UniformTypeIdentifiers

extension UTType {
    /// `app.grimoire.collection-backup`, a kind of JSON.
    static let grimoireBackup = UTType(exportedAs: BackupFormat.typeIdentifier, conformingTo: .json)
}
