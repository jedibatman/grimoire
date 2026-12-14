// Event payloads (design, Decision 9): only integers, finite numbers, booleans, and tokens
// from a fixed list, under keys and tokens matching ^[a-z][a-z0-9_]{0,31}$, at most 8 keys
// and 512 encoded bytes, encoded as one JSON object with sorted keys.
import Foundation
import Testing
@testable import GrimoireEvents

private enum Shade: String, EventToken { case light, dark }
private enum BadToken: String, EventToken { case upper = "Upper" }
private enum LongToken: String, EventToken {
    case long = "t_23456789012345678901234567890a"  // 32 characters, the longest a token may be
}
private enum TooLongToken: String, EventToken {
    case tooLong = "t_23456789012345678901234567890ab"  // 33 characters
}

// A token type with a free-text raw value and no cases: what the allCases check refuses.
private struct Sneaky: EventToken { var rawValue: String; static var allCases: [Sneaky] { [] } }

private struct Probe: UsageEvent {
    static let name: EventName = "probe_event"
    var payload: EventPayload
}

private struct BadlyNamed: UsageEvent {
    static let name: EventName = "Bad-Name"
    var payload = EventPayload()
}

struct EventPayloadTests {
    @Test func anEmptyPayloadIsValidAndEncodesAsAnEmptyObject() throws {
        let payload = EventPayload()
        #expect(payload.isValid)
        #expect(payload.keys.isEmpty)
        #expect(try payload.jsonText() == "{}")
    }

    @Test func encodingSortsKeys() throws {
        var payload = EventPayload()
        payload.set("zeta", true)
        payload.set("alpha", 1)
        payload.set("mid", 0.5)
        #expect(payload.keys == ["alpha", "mid", "zeta"])
        #expect(try payload.jsonText() == #"{"alpha":1,"mid":0.5,"zeta":true}"#)
    }

    @Test func aTokenEncodesAsItsRawValue() throws {
        var payload = EventPayload()
        payload.set("shade", Shade.dark)
        #expect(payload.isValid)
        #expect(try payload.jsonText() == #"{"shade":"dark"}"#)
    }

    @Test func settingAKeyAgainReplacesItsValue() throws {
        var payload = EventPayload()
        payload.set("count", 1)
        payload.set("count", false)
        #expect(payload.keys == ["count"])
        #expect(try payload.jsonText() == #"{"count":false}"#)
    }

    @Test func eachValueKeepsItsKind() {
        var payload = EventPayload()
        payload.set("a", 3)
        payload.set("b", 2.5)
        payload.set("c", true)
        payload.set("d", Shade.light)
        #expect(payload.values == ["a": .int(3), "b": .number(2.5), "c": .bool(true), "d": .token("light")])
    }

    @Test(arguments: ["", "Upper", "1st", "_lead", "has-dash", "has space", "k_23456789012345678901234567890ab"])
    func aKeyOutsideThePatternMakesTheEventInvalid(key: String) {
        var payload = EventPayload()
        payload.set(key, 1)
        #expect(!payload.isValid)
        #expect(!Probe(payload: payload).isValid)
    }

    @Test func aKeyOfThirtyTwoCharactersIsValid() {
        var payload = EventPayload()
        payload.set("k_23456789012345678901234567890a", 1)
        #expect(payload.isValid)
    }

    @Test func aTokenOutsideThePatternMakesTheEventInvalid() {
        var bad = EventPayload()
        bad.set("token", BadToken.upper)
        #expect(!bad.isValid)
        var tooLong = EventPayload()
        tooLong.set("token", TooLongToken.tooLong)
        #expect(!tooLong.isValid)
        var longest = EventPayload()
        longest.set("token", LongToken.long)
        #expect(longest.isValid)
    }

    @Test func aTokenThatIsNotOneOfItsTypesCasesMakesTheEventInvalid() async throws {
        var payload = EventPayload()
        payload.set("card", Sneaky(rawValue: "lightning_bolt"))
        #expect(!payload.isValid)
        #expect(payload.values.isEmpty)

        let log = try EventLog.inMemory(appVersion: "0.1.0 (1)")
        log.record(Probe(payload: payload))
        await log.flush()
        #expect(await log.writeFailures == 1)
        #expect(try await log.count() == 0)
    }

    @Test func anInvalidKeyStaysInvalidAfterItIsSetAgainWithAValidValue() {
        var payload = EventPayload()
        payload.set("Bad", 1)
        payload.set("Bad", 2)
        payload.set("good", 3)
        #expect(!payload.isValid)
    }

    @Test func eightKeysAreValidAndANinthMakesTheEventInvalid() {
        var payload = EventPayload()
        for index in 1...8 { payload.set("key_\(index)", index) }
        #expect(payload.isValid)
        payload.set("key_9", 9)
        #expect(!payload.isValid)
        #expect(!Probe(payload: payload).isValid)
    }

    @Test func anEncodedPayloadOverFiveHundredTwelveBytesMakesTheEventInvalid() throws {
        // Eight 32-character keys with 32-character tokens encode to 561 bytes.
        var payload = EventPayload()
        for index in 1...8 { payload.set("k\(index)_3456789012345678901234567890a", LongToken.long) }
        #expect(try payload.jsonText().utf8.count > 512)
        #expect(!payload.isValid)
        #expect(!Probe(payload: payload).isValid)
    }

    @Test func anEncodedPayloadOfFiveHundredTwelveBytesIsValid() throws {
        // Seven keys of 32-character tokens (491 bytes) plus `,"k8":` and a 15-digit number.
        var payload = EventPayload()
        for index in 1...7 { payload.set("k\(index)_3456789012345678901234567890a", LongToken.long) }
        let base = try payload.jsonText().utf8.count
        let digits = 512 - base - #","k8":"#.utf8.count
        payload.set("k8", Int(String(repeating: "9", count: digits))!)
        #expect(try payload.jsonText().utf8.count == 512)
        #expect(payload.isValid)
    }

    @Test func anEncodedPayloadOfFiveHundredThirteenBytesIsInvalid() throws {
        // As above, with a 16-digit number.
        var payload = EventPayload()
        for index in 1...7 { payload.set("k\(index)_3456789012345678901234567890a", LongToken.long) }
        let base = try payload.jsonText().utf8.count
        let digits = 513 - base - #","k8":"#.utf8.count
        payload.set("k8", Int(String(repeating: "9", count: digits))!)
        #expect(try payload.jsonText().utf8.count == 513)
        #expect(!payload.isValid)
    }

    @Test(arguments: [Double.nan, Double.infinity, -Double.infinity])
    func aNonFiniteDoubleMakesTheEventInvalid(value: Double) {
        var payload = EventPayload()
        payload.set("ratio", value)
        #expect(!payload.isValid)
        #expect(!Probe(payload: payload).isValid)
    }

    @Test func aNonFiniteDoubleStaysInvalidAfterItIsReplaced() {
        var payload = EventPayload()
        payload.set("ratio", Double.nan)
        payload.set("ratio", 0.5)
        #expect(!payload.isValid)
    }

    @Test func anEventNameOutsideItsPatternMakesTheEventInvalid() {
        #expect(Probe(payload: EventPayload()).isValid)
        #expect(!BadlyNamed().isValid)
        #expect(EventName(rawValue: "a_\(String(repeating: "b", count: 62))").isValid)     // 64 characters
        #expect(!EventName(rawValue: "a_\(String(repeating: "b", count: 63))").isValid)    // 65 characters
        #expect(!EventName(rawValue: "").isValid)
    }

    @Test func schemaVersionDefaultsToOne() {
        #expect(Probe.schemaVersion == 1)
    }
}
