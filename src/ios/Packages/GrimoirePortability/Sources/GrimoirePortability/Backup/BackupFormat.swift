// Grimoire collection backup format version 1 (change add-collection-backup-format's design,
// "Format Version 1", "File Identity", and "Limits").
import Foundation
import GrimoireData

public enum BackupFormat {
    public static let formatName = "grimoire-collection-backup"
    public static let version = 1
    public static let maxFileBytes = 67_108_864
    public static let maxCopies = 100_000
    public static let maxTextCodePoints = 255   // after normalization
    public static let fileExtension = "grimoirebackup"
    public static let mediaType = "application/vnd.grimoire.collection-backup+json"
    public static let typeIdentifier = "app.grimoire.collection-backup"

    static let maxSourceLength = 32
    static let games = ["mtg", "pokemon", "lorcana", "yugioh", "other"]
    static let printGame = "mtg"   // the only game whose copies may name a catalog print

    /// `grimoire-YYYY-MM-DD.grimoirebackup`, the day in UTC.
    public static func fileName(exportedAt: Date) -> String {
        "grimoire-\(Timestamp.string(from: exportedAt).prefix(10)).\(fileExtension)"
    }
}
