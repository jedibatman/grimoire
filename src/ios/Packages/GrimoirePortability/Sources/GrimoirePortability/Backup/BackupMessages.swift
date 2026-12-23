// The sentence for each backup issue. They are the web's (change add-collection-backup-format's
// design, "File-Level Issues", "Row Errors", and "Row Warnings"), except print_not_in_catalog:
// the web restores such a copy without its print, and the phone keeps the print.

public enum BackupMessages {
    public static func message(for issue: BackupFileIssue) -> String {
        switch issue {
        case .fileTooLarge: "The file is larger than 64 MiB."
        case .invalidEncoding: "The file is not UTF-8 text."
        case .malformedJSON: "The file is not valid JSON."
        case .unsupportedFormat: "The file is not a Grimoire backup."
        case .newerVersion: "This backup was made by a newer version of Grimoire. Update Grimoire, then try again."
        case .unsupportedVersion: "This backup's version is not supported."
        case .invalidDocument: "The backup is damaged: its header is incomplete or invalid."
        case .tooManyCopies: "The backup has more than 100,000 copies."
        case .duplicateCopyID: "The backup is damaged: two copies share one id."
        case .noImportableCopies: "Nothing in this backup can be imported."
        case .rowErrorsBlockReplace:
            "Replace needs every copy in the backup to be valid. Fix or remove the copies with errors, or use Merge."
        }
    }

    public static func message(for error: BackupRowError) -> String {
        switch error {
        case .invalidCopy: "This copy is not a JSON object."
        case .invalidID: "This copy's id is missing or is not a valid id."
        case .invalidGame: "This copy's game is missing or not supported."
        case .invalidName: "This copy's name is missing, longer than 255 characters, or holds a character that isn't allowed."
        case .invalidSetCode: "This copy's set code is longer than 255 characters or isn't text."
        case .invalidCollectorNumber: "This copy's collector number is longer than 255 characters or isn't text."
        case .invalidPrintID: "This copy's catalog print id is not a valid id."
        case .printGameMismatch: "Only Magic copies can name a catalog print."
        case .invalidFinish: "This copy's finish is missing or not supported."
        case .invalidCondition: "This copy's condition is missing or not supported."
        case .invalidNotes: "This copy's notes are longer than 255 characters or aren't text."
        case .invalidTimestamp: "This copy's dates are missing, not valid, or out of order."
        }
    }

    public static func message(for warning: BackupRowWarning) -> String {
        switch warning {
        case .printNotInCatalog:
            "This print isn't in this iPhone's card catalog. The copy keeps its print and has no price here."
        case .identityFromCatalog: "The card details differ from the catalog. The catalog's details are used."
        case .finishNotOffered: "The catalog doesn't list this finish for this print. The copy keeps it."
        case .futureTimestamp:
            "This copy was changed more than a day in the future. Check the clock of the device that made the backup."
        case .sameTimeDiffers: "This copy changed at the same time here and in the backup. The copy here is kept."
        case .printLinkRemoved: "Saving removes this copy's link to its catalog print."
        }
    }
}
