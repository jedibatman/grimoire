// The Data And Trademarks notices of the About screen (design, Global Constraints, "App
// Strings"), as Markdown so their links work. scripts/ios/about-notice.test.mjs fails when the
// Fan Content Policy notice or the Scryfall non-endorsement sentence differs from the
// README's, and when the Scryfall and Wizards notices stop naming the bundled symbol images
// and set symbols. Keep each notice on one line, as one string literal.
enum AboutNotice {
    static let scryfall = "Card data and prices, and the mana and set symbol images bundled in the app, come from [Scryfall](https://scryfall.com). Card images load from Scryfall when you view them. Grimoire is not produced by or endorsed by Scryfall."
    static let wizards = "Magic: The Gathering card names, card text, mana symbols, set symbols, and other game content belong to Wizards of the Coast."
    static let fanContentPolicy = "Grimoire is unofficial Fan Content permitted under the [Fan Content Policy](https://company.wizards.com/en/legal/fancontentpolicy). Not approved/endorsed by Wizards. Portions of the materials used are property of Wizards of the Coast. ©Wizards of the Coast LLC."
    static let license = "The MIT license covers Grimoire's own code and documentation only, not Scryfall data or Wizards of the Coast content."

    /// In the order the About screen shows them.
    static let all = [scryfall, wizards, fanContentPolicy, license]
}
