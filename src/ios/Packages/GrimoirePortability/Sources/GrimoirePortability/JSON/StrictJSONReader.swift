// The strict JSON reader of backup files (design, Decision 2). It reports what Foundation's
// parsers hide: a repeated member name, a number's own text, text no database can store, and
// nesting past the format's limit. One pass over the bytes (RFC 8259), with a list of open
// containers in place of recursion, so no file can overflow the stack.
import Foundation

enum StrictJSONError: Error, Equatable {
    case invalidEncoding   // not UTF-8
    case malformed         // not one JSON value, or a repeated or unreadable member name, or too deep
}

/// One member's value. Values compare by their scalars, never with `==`, which takes
/// canonically equivalent text as equal; so this is not Equatable.
enum JSONMemberValue: Sendable {
    case null
    case bool(Bool)
    case number(String)   // the token as written: `1.0` and `1` differ
    case text(String)
    case invalidText      // a string holding U+0000 or an unpaired surrogate escape
    case container        // an array or object, checked but not kept
}

/// An object's members in file order. No two names are the same scalars.
struct JSONMembers: Sendable {
    fileprivate(set) var all: [(name: String, value: JSONMemberValue)] = []

    /// The value of the member named exactly `name`.
    subscript(name: String) -> JSONMemberValue? {
        all.first { $0.name.utf8.elementsEqual(name.utf8) }?.value
    }
}

/// One element of the top-level `copies` array.
struct RawCopy: Sendable {
    let members: JSONMembers?   // nil when the element is not an object
}

struct StrictJSONDocument: Sendable {
    let members: JSONMembers?   // nil when the top-level value is not an object
    let copies: [RawCopy]?      // the first copies; nil when the object has no `copies` array
    let copyCount: Int          // every element of `copies`, kept or not
}

enum StrictJSONReader {
    static let maxDepth = 64

    /// Reads a whole file. Copies past the first `limit` are checked and counted but not kept,
    /// so a file of millions of tiny copies does not fill memory before its count is known.
    static func read(_ data: Data, keepingCopies limit: Int) throws(StrictJSONError) -> StrictJSONDocument {
        let bytes = data.span
        do {
            _ = try UTF8Span(validating: bytes)
        } catch {
            throw .invalidEncoding
        }
        var parser = Parser(copyLimit: limit)
        return try parser.parse(bytes)
    }
}

/// The parse's state. The bytes, already known to be UTF-8, are passed to each step, since a
/// `Span` cannot be stored; its bounds checks stay on in release builds.
private struct Parser {
    enum Container { case document, copies, copy, object, array }

    struct Frame {
        let container: Container
        var isEmpty = true
        var names: Set<ExactName> = []   // an object's member names so far

        var isArray: Bool { container == .copies || container == .array }
    }

    let copyLimit: Int
    var position = 0
    var open: [Frame] = []
    var members: JSONMembers?
    var copies: [RawCopy]?
    var copyCount = 0
    var copyMembers = JSONMembers()   // of the open copy
    var unescaped: [UInt8] = []       // reused by each string that has an escape

    init(copyLimit: Int) { self.copyLimit = copyLimit }

    mutating func parse(_ bytes: Span<UInt8>) throws(StrictJSONError) -> StrictJSONDocument {
        if bytes.count >= 3, bytes[0] == 0xEF, bytes[1] == 0xBB, bytes[2] == 0xBF { position = 3 }
        skipWhitespace(bytes)
        _ = try value(bytes, keep: false, object: .document)
        while !open.isEmpty { try step(bytes) }
        skipWhitespace(bytes)
        guard position == bytes.count else { throw .malformed }
        return StrictJSONDocument(members: members, copies: copies, copyCount: copyCount)
    }

    /// Closes the innermost open container, or reads its next member or element. A container
    /// that value opens is left open for the next steps.
    private mutating func step(_ bytes: Span<UInt8>) throws(StrictJSONError) {
        let top = open.count - 1
        skipWhitespace(bytes)
        if peek(bytes) == UInt8(ascii: open[top].isArray ? "]" : "}") {
            position += 1
            close()
            return
        }
        if open[top].isEmpty {
            open[top].isEmpty = false
        } else {
            try take(UInt8(ascii: ","), bytes)
            skipWhitespace(bytes)
        }
        switch open[top].container {
        case .document:
            let name = try memberName(bytes)
            let isCopies = name.utf8.elementsEqual("copies".utf8)
            let value = try value(bytes, keep: true, array: isCopies ? .copies : .array)
            members?.all.append((name, value))
        case .copies:
            copyCount += 1
            _ = try value(bytes, keep: false, object: .copy)
            if open[open.count - 1].container != .copy { keep(RawCopy(members: nil)) }
        case .copy:
            let name = try memberName(bytes)
            let value = try value(bytes, keep: copyCount <= copyLimit)
            if copyCount <= copyLimit { copyMembers.all.append((name, value)) }
        case .object:
            _ = try memberName(bytes)
            _ = try value(bytes, keep: false)
        case .array:
            _ = try value(bytes, keep: false)
        }
    }

    private mutating func close() {
        if open.removeLast().container == .copy {
            keep(RawCopy(members: copyMembers))
            copyMembers = JSONMembers()
        }
    }

    private mutating func keep(_ copy: RawCopy) {
        if copyCount <= copyLimit { copies?.append(copy) }
    }

    /// Reads a name and its colon. A name with an unpaired surrogate, or one the object already
    /// has, makes the file malformed.
    private mutating func memberName(_ bytes: Span<UInt8>) throws(StrictJSONError) -> String {
        guard peek(bytes) == UInt8(ascii: "\"") else { throw .malformed }
        let name = try string(bytes, keep: true)
        guard !name.hasUnpairedSurrogate, open[open.count - 1].names.insert(ExactName(text: name.text)).inserted else {
            throw .malformed
        }
        skipWhitespace(bytes)
        try take(UInt8(ascii: ":"), bytes)
        skipWhitespace(bytes)
        return name.text
    }

    /// Reads a scalar, or opens an array or object as the given container. Without `keep` the
    /// value is only checked, and its text is empty.
    private mutating func value(
        _ bytes: Span<UInt8>, keep: Bool, object: Container = .object, array: Container = .array
    ) throws(StrictJSONError) -> JSONMemberValue {
        switch peek(bytes) {
        case UInt8(ascii: "{"):
            try open(object)
            return .container
        case UInt8(ascii: "["):
            try open(array)
            return .container
        case UInt8(ascii: "\""):
            let string = try string(bytes, keep: keep)
            return string.hasUnpairedSurrogate || string.hasNull ? .invalidText : .text(string.text)
        case UInt8(ascii: "t"):
            try literal("true", bytes)
            return .bool(true)
        case UInt8(ascii: "f"):
            try literal("false", bytes)
            return .bool(false)
        case UInt8(ascii: "n"):
            try literal("null", bytes)
            return .null
        default:
            return .number(try number(bytes, keep: keep))
        }
    }

    private mutating func open(_ container: Container) throws(StrictJSONError) {
        guard open.count < StrictJSONReader.maxDepth else { throw .malformed }
        position += 1
        open.append(Frame(container: container))
        switch container {
        case .document: members = JSONMembers()
        case .copies: copies = []
        case .copy, .object, .array: break
        }
    }

    private mutating func literal(_ word: StaticString, _ bytes: Span<UInt8>) throws(StrictJSONError) {
        for index in 0..<word.utf8CodeUnitCount { try take(word.utf8Start[index], bytes) }
    }

    /// `-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][+-]?[0-9]+)?`. What follows the token is the next step's to refuse.
    private mutating func number(_ bytes: Span<UInt8>, keep: Bool) throws(StrictJSONError) -> String {
        let start = position
        if peek(bytes) == UInt8(ascii: "-") { position += 1 }
        if peek(bytes) == UInt8(ascii: "0") {
            position += 1
        } else {
            try digits(bytes)
        }
        if peek(bytes) == UInt8(ascii: ".") {
            position += 1
            try digits(bytes)
        }
        if peek(bytes) == UInt8(ascii: "e") || peek(bytes) == UInt8(ascii: "E") {
            position += 1
            if peek(bytes) == UInt8(ascii: "+") || peek(bytes) == UInt8(ascii: "-") { position += 1 }
            try digits(bytes)
        }
        return keep ? text(bytes, start..<position) : ""
    }

    /// One or more digits.
    private mutating func digits(_ bytes: Span<UInt8>) throws(StrictJSONError) {
        let start = position
        while let byte = peek(bytes), UInt8(ascii: "0")...UInt8(ascii: "9") ~= byte { position += 1 }
        guard position > start else { throw .malformed }
    }

    struct StringToken {
        var text = ""
        var hasNull = false
        var hasUnpairedSurrogate = false
    }

    /// Reads a string from its opening quote. Text between escapes is copied a run at a time.
    private mutating func string(_ bytes: Span<UInt8>, keep: Bool) throws(StrictJSONError) -> StringToken {
        var token = StringToken()
        position += 1
        var runStart = position
        var hasEscape = false
        while let byte = peek(bytes) {
            switch byte {
            case UInt8(ascii: "\""):
                if keep {
                    if hasEscape {
                        append(bytes, runStart..<position)
                        token.text = String(decoding: unescaped, as: UTF8.self)
                    } else {
                        token.text = text(bytes, runStart..<position)
                    }
                }
                position += 1
                return token
            case UInt8(ascii: "\\"):
                if !hasEscape {
                    hasEscape = true
                    unescaped.removeAll(keepingCapacity: true)
                }
                if keep { append(bytes, runStart..<position) }
                position += 1
                try escape(bytes, into: &token, keep: keep)
                runStart = position
            case 0x00..<0x20:
                throw .malformed
            default:
                position += 1
            }
        }
        throw .malformed
    }

    /// Reads one escape after its backslash; a high surrogate escape takes the low one after it.
    private mutating func escape(_ bytes: Span<UInt8>, into token: inout StringToken, keep: Bool) throws(StrictJSONError) {
        guard let byte = peek(bytes) else { throw .malformed }
        position += 1
        let scalar: Unicode.Scalar
        switch byte {
        case UInt8(ascii: "\""), UInt8(ascii: "\\"), UInt8(ascii: "/"): scalar = Unicode.Scalar(byte)
        case UInt8(ascii: "b"): scalar = "\u{8}"
        case UInt8(ascii: "f"): scalar = "\u{C}"
        case UInt8(ascii: "n"): scalar = "\n"
        case UInt8(ascii: "r"): scalar = "\r"
        case UInt8(ascii: "t"): scalar = "\t"
        case UInt8(ascii: "u"):
            var code = try hexDigits(bytes)
            if UTF16.isLeadSurrogate(UInt16(code)), peek(bytes) == UInt8(ascii: "\\"), peek(bytes, ahead: 1) == UInt8(ascii: "u") {
                let afterLead = position
                position += 2
                let trail = try hexDigits(bytes)
                if UTF16.isTrailSurrogate(UInt16(trail)) {
                    code = 0x10000 + (code - 0xD800) << 10 + (trail - 0xDC00)
                } else {
                    position = afterLead   // the second escape stands on its own
                }
            }
            // Only a surrogate left alone is no scalar.
            guard let value = Unicode.Scalar(code) else {
                token.hasUnpairedSurrogate = true
                return
            }
            scalar = value
        default: throw .malformed
        }
        if scalar.value == 0 { token.hasNull = true }
        if keep { unescaped.append(contentsOf: scalar.utf8) }
    }

    /// Exactly four hexadecimal digits, in either case.
    private mutating func hexDigits(_ bytes: Span<UInt8>) throws(StrictJSONError) -> UInt32 {
        var code: UInt32 = 0
        for _ in 0..<4 {
            let digit: UInt8
            switch peek(bytes) {
            case let byte? where UInt8(ascii: "0")...UInt8(ascii: "9") ~= byte: digit = byte - UInt8(ascii: "0")
            case let byte? where UInt8(ascii: "a")...UInt8(ascii: "f") ~= byte: digit = byte - UInt8(ascii: "a") + 10
            case let byte? where UInt8(ascii: "A")...UInt8(ascii: "F") ~= byte: digit = byte - UInt8(ascii: "A") + 10
            default: throw .malformed
            }
            code = code << 4 | UInt32(digit)
            position += 1
        }
        return code
    }

    // Bytes

    private func peek(_ bytes: Span<UInt8>, ahead: Int = 0) -> UInt8? {
        position + ahead < bytes.count ? bytes[position + ahead] : nil
    }

    private mutating func take(_ expected: UInt8, _ bytes: Span<UInt8>) throws(StrictJSONError) {
        guard peek(bytes) == expected else { throw .malformed }
        position += 1
    }

    private mutating func skipWhitespace(_ bytes: Span<UInt8>) {
        while let byte = peek(bytes), byte == 0x20 || byte == 0x0A || byte == 0x0D || byte == 0x09 { position += 1 }
    }

    /// The bytes of `range`, which starts and ends beside ASCII, as text.
    private func text(_ bytes: Span<UInt8>, _ range: Range<Int>) -> String {
        bytes.extracting(range).withUnsafeBufferPointer { String(decoding: $0, as: UTF8.self) }
    }

    private mutating func append(_ bytes: Span<UInt8>, _ range: Range<Int>) {
        bytes.extracting(range).withUnsafeBufferPointer { unescaped.append(contentsOf: $0) }
    }
}

/// A member name that is equal only to the same scalars; String's own equality and hash take
/// canonically equivalent names as one. Names here have no unpaired surrogate, so equal UTF-8
/// is equal scalars.
private struct ExactName: Hashable {
    let text: String

    static func == (a: ExactName, b: ExactName) -> Bool { a.text.utf8.elementsEqual(b.text.utf8) }

    func hash(into hasher: inout Hasher) {
        for byte in text.utf8 { hasher.combine(byte) }
        hasher.combine(0xFF as UInt8)
    }
}
