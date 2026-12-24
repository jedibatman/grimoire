// A written backup as the file exporter and the share sheet offer it (design, Decision 11).
import CoreTransferable
import Foundation

struct BackupFile: Transferable, Equatable {
    /// The export's file, which must stay in place while it is offered.
    let url: URL

    static var transferRepresentation: some TransferRepresentation {
        FileRepresentation(exportedContentType: .grimoireBackup) { SentTransferredFile($0.url) }
            .suggestedFileName { $0.url.lastPathComponent }
    }
}
