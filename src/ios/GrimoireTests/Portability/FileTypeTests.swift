// The backup file type (design, Decision 11 and "src/ios/Config/Grimoire-Info.plist"): what the
// built app declares, and that the hand-written keys joined the generated ones.
import Foundation
import GrimoirePortability
import Testing
import UniformTypeIdentifiers

@testable import Grimoire

/// Names the unit test bundle.
private final class TestBundleMarker {}

struct FileTypeTests {
    private static var app: [String: Any] { Bundle.main.infoDictionary ?? [:] }

    @Test func theAppExportsTheBackupType() throws {
        let types = try #require(Self.app["UTExportedTypeDeclarations"] as? [[String: Any]])
        #expect(types.count == 1)
        let type = try #require(types.first)
        #expect(type["UTTypeIdentifier"] as? String == BackupFormat.typeIdentifier)
        #expect(type["UTTypeDescription"] as? String == "Grimoire Backup")
        #expect(type["UTTypeConformsTo"] as? [String] == ["public.json"])
        #expect(
            type["UTTypeTagSpecification"] as? [String: [String]]
                == ["public.filename-extension": [BackupFormat.fileExtension], "public.mime-type": [BackupFormat.mediaType]])
    }

    @Test func theAppOwnsTheBackupTypeAndClaimsNoOther() throws {
        let documents = try #require(Self.app["CFBundleDocumentTypes"] as? [[String: Any]])
        #expect(documents.count == 1)
        let document = try #require(documents.first)
        #expect(document["CFBundleTypeName"] as? String == "Grimoire Backup")
        #expect(document["CFBundleTypeRole"] as? String == "Viewer")
        #expect(document["LSHandlerRank"] as? String == "Owner")
        #expect(document["LSItemContentTypes"] as? [String] == [BackupFormat.typeIdentifier])
    }

    @Test func theSwiftTypeIsTheDeclaredOne() {
        #expect(UTType.grimoireBackup.identifier == "app.grimoire.collection-backup")
        #expect(UTType.grimoireBackup.isDeclared)
        #expect(UTType.grimoireBackup.conforms(to: .json))
        #expect(UTType.grimoireBackup.preferredFilenameExtension == "grimoirebackup")
        #expect(UTType.grimoireBackup.preferredMIMEType == "application/vnd.grimoire.collection-backup+json")
        #expect(UTType(filenameExtension: "grimoirebackup") == .grimoireBackup)
    }

    @Test func theDocumentsFolderShowsInFilesAndFilesOpenInPlace() {
        #expect(Self.app["UIFileSharingEnabled"] as? Bool == true)
        #expect(Self.app["LSSupportsOpeningDocumentsInPlace"] as? Bool == true)
    }

    @Test func theGeneratedKeysAreStillThere() throws {
        #expect(Self.app["CFBundleDisplayName"] as? String == "Grimoire")
        #expect(Self.app["UISupportedInterfaceOrientations"] as? [String] == ["UIInterfaceOrientationPortrait"])
        #expect(Self.app["UILaunchScreen"] is [String: Any])
        #expect(Self.app["UIApplicationSceneManifest"] is [String: Any])
        #expect(Self.app["CFBundleShortVersionString"] is String)
    }

    @Test func theUnitTestBundleDeclaresNoType() {
        let tests = Bundle(for: TestBundleMarker.self)
        #expect(tests != Bundle.main)
        #expect(tests.object(forInfoDictionaryKey: "UTExportedTypeDeclarations") == nil)
        #expect(tests.object(forInfoDictionaryKey: "CFBundleDocumentTypes") == nil)
    }
}
