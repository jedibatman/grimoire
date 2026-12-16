// TextCase maps text through the tables generated from the web's case table (change
// add-ios-catalog-and-collection, Decision 22 and task 6.4), never through the system's
// Unicode data, so the phone cases text as the web's TextCaseMapping does in production.
import Foundation
import Testing
@testable import GrimoireData

@Suite struct TextCaseTests {
    @Test func capitalIWithDotAboveLowersToIAndACombiningDot() {
        #expect(TextCase.lower("\u{130}").unicodeScalars.map(\.value) == [0x69, 0x307])
        #expect(TextCase.lower("\u{130}stanbul") == "i\u{307}stanbul")
        // .NET's invariant lower case leaves U+0130 unchanged.
        #expect(TextCase.lowerSimple("\u{130}").unicodeScalars.map(\.value) == [0x130])
    }

    @Test func dotlessIUpperCasesToI() {
        #expect(TextCase.upper("\u{131}") == "I")
        #expect(TextCase.upperSimple("\u{131}").unicodeScalars.map(\.value) == [0x131])
    }

    @Test func sigmaLowersToMedialSigmaInEveryPosition() {
        #expect(TextCase.lower("\u{3A3}") == "\u{3C3}")
        #expect(TextCase.lower("\u{3A3}\u{391}\u{3A3}") == "\u{3C3}\u{3B1}\u{3C3}")
        #expect(TextCase.lower("\u{39F}\u{394}\u{3A5}\u{3A3}\u{3A3}\u{395}\u{3A5}\u{3A3}") == "\u{3BF}\u{3B4}\u{3C5}\u{3C3}\u{3C3}\u{3B5}\u{3C5}\u{3C3}")
        #expect(!TextCase.lower("\u{3A3}\u{391}\u{3A3}").unicodeScalars.contains("\u{3C2}"))
    }

    @Test func capitalSharpSLowersToSharpS() {
        #expect(TextCase.lower("\u{1E9E}") == "\u{DF}")
        #expect(TextCase.lowerSimple("\u{1E9E}") == "\u{DF}")
    }

    @Test func anASCIINameLowers() {
        #expect(TextCase.lower("Lightning Bolt") == "lightning bolt")
        #expect(TextCase.lowerSimple("Lightning Bolt") == "lightning bolt")
        #expect(TextCase.upper("Lightning Bolt") == "LIGHTNING BOLT")
        #expect(TextCase.upper("m10") == "M10")
    }

    @Test func sharpSUpperCasesToDoubleSOnlyInFull() {
        #expect(TextCase.upper("stra\u{DF}e") == "STRASSE")
        #expect(TextCase.upperSimple("stra\u{DF}e") == "STRA\u{DF}E")
    }

    @Test func longSUpperCasesToItselfAsInProductionsInvariantMode() {
        #expect(TextCase.upper("\u{17F}") == "\u{17F}")
        #expect(TextCase.upperSimple("\u{17F}") == "\u{17F}")
    }

    @Test func supplementaryScalarsMap() {
        // Adlam capital and small alif.
        #expect(TextCase.lower("\u{1E900}") == "\u{1E922}")
        #expect(TextCase.upper("\u{1E922}") == "\u{1E900}")
    }

    @Test func aScalarOutsideTheTablesMapsToItself() {
        for text in ["1", "\u{20AC}", "\u{1F600}", "\u{301}", "\u{4E00}", "", " "] {
            #expect(TextCase.lower(text) == text)
            #expect(TextCase.lowerSimple(text) == text)
            #expect(TextCase.upper(text) == text)
            #expect(TextCase.upperSimple(text) == text)
        }
        // A decomposed letter stays decomposed: only the base letter maps.
        #expect(TextCase.lower("E\u{301}").unicodeScalars.map(\.value) == [0x65, 0x301])
    }

    @Test func aLetterOnlyANewerICUMapsIsLeftAlone() {
        // The table is written in invariant mode, which leaves U+A7CE (a letter some ICU builds map) alone.
        #expect(TextCase.lower("\u{A7CE}") == "\u{A7CE}")
    }

    @Test func theGeneratedTablesAreSortedAndConsistent() {
        for table in [TextCaseTable.lower, TextCaseTable.upper] {
            #expect(table.scalars.count == table.simple.count)
            #expect(zip(table.scalars, table.scalars.dropFirst()).allSatisfy { $0 < $1 })
            #expect(zip(table.expansionScalars, table.expansionScalars.dropFirst()).allSatisfy { $0 < $1 })
            #expect(table.expansionStarts.count == table.expansionScalars.count + 1)
            #expect(table.expansionStarts.last == table.expansionValues.count)
            #expect(table.expansionScalars.allSatisfy { table.scalars.contains($0) })
        }
        #expect(TextCaseTable.lower.expansionScalars == [0x130])
    }

    @Test func aCopysSetCodeUpperCasesByTheTable() {
        // U+017F: production's Upcase keeps it, where the system's case data gives `S`.
        let copy = Copy(id: UUID(), name: "Invented Relic", setCode: " ab\u{17F} ", collectorNumber: "1", catalogPrintID: nil,
                        finish: .nonfoil, notes: nil, insertedAt: Date(), updatedAt: Date())
        #expect(copy.normalized().setCode == "AB\u{17F}")
    }
}
