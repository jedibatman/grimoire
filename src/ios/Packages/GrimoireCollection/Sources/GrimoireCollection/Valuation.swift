// Group valuation, the web's `collection-management` "Finish-Aware And Condition-Aware
// Valuation" and CollectionValuationProductRule (design, Decision 12 and Global Constraints,
// Valuation), in exact decimals; and USD display, rounded half up to cents.
import Foundation
import GrimoireData

public enum ValuationStatus: String, Sendable { case priced, missingFinish = "missing_finish", missingPrice = "missing_price" }

public struct Valuation: Sendable, Equatable {
    public let status: ValuationStatus
    public let unitPriceUSD, estimatedValueUSD: Decimal?

    static let missingFinish = Valuation(status: .missingFinish, unitPriceUSD: nil, estimatedValueUSD: nil)
    static let missingPrice = Valuation(status: .missingPrice, unitPriceUSD: nil, estimatedValueUSD: nil)

    /// `missing_price` without a print or copies; `missing_finish` for `unknown` with a print;
    /// `missing_price` without a base price; otherwise the unit price and
    /// `unit × (copies × multiplier)`, unrounded.
    static func value(copyCount: Int, finish: Finish, condition: Condition, print: EffectivePrint?) -> Valuation {
        guard let print, copyCount > 0 else { return .missingPrice }
        if finish == .unknown { return .missingFinish }
        guard let unit = basePrice(print.prices, finish: finish) else { return .missingPrice }
        return Valuation(
            status: .priced, unitPriceUSD: unit, estimatedValueUSD: unit * (Decimal(copyCount) * multiplier(condition)))
    }

    /// Nonfoil the USD price; foil the foil price, else USD; etched the etched price, else
    /// foil, else USD; `unknown` none.
    static func basePrice(_ prices: CatalogPrices, finish: Finish) -> Decimal? {
        switch finish {
        case .nonfoil: prices.usd
        case .foil: prices.usdFoil ?? prices.usd
        case .etched: prices.usdEtched ?? prices.usdFoil ?? prices.usd
        case .unknown: nil
        }
    }

    /// The condition multiplier, built from integer hundredths so no binary fraction enters it.
    static func multiplier(_ condition: Condition) -> Decimal {
        let hundredths = switch condition {
        case .mint: 110
        case .nearMint: 100
        case .lightPlayed: 85
        case .moderatelyPlayed: 70
        case .heavilyPlayed: 50
        case .damaged: 30
        }
        return Decimal(sign: .plus, exponent: -2, significand: Decimal(hundredths))
    }
}

public enum USDFormat {
    /// "$1,234.56": rounded half up to cents, thousands grouped with commas, whatever the locale.
    public static func string(_ value: Decimal) -> String {
        var source = value
        var rounded = Decimal()
        NSDecimalRound(&rounded, &source, 2, .plain)
        let negative = rounded < 0
        // Decimal's description is locale-independent: digits, an optional "-", and "." before any fraction.
        let digits = "\(negative ? -rounded : rounded)"
        let parts = digits.split(separator: ".", omittingEmptySubsequences: false)
        let whole = Array(parts[0])
        let fraction = parts.count > 1 ? String(parts[1]) : ""
        var grouped = ""
        for (index, digit) in whole.enumerated() {
            if index > 0, (whole.count - index) % 3 == 0 { grouped.append(",") }
            grouped.append(digit)
        }
        let cents = fraction.padding(toLength: 2, withPad: "0", startingAt: 0)
        return "\(negative ? "-" : "")$\(grouped).\(cents)"
    }
}
