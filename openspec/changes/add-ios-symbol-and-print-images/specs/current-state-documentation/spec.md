## MODIFIED Requirements

### Requirement: Third-Party Data Notice And Security Policy
`README.md` SHALL carry a `Data And Trademarks` section stating that the MIT license in `LICENSE` covers Grimoire's own code and documentation only; that the Scryfall data the repository holds (the catalog seed bundle's card, set, and symbol files under `src/catalog-seed/mtg`, the bundled symbology file, the iPhone app's symbol images in `src/ios/Grimoire/Resources/Symbols.xcassets` and their lock `src/ios/Config/symbol-images.lock.json`, and the Scryfall-derived test fixtures) comes from Scryfall and is not covered by the MIT license; that Grimoire is not produced by or endorsed by Scryfall; that Magic: The Gathering names, card text, and symbols belong to Wizards of the Coast; and Wizards of the Coast's Fan Content Policy notice verbatim. `LICENSE` SHALL remain the unmodified MIT license text. The repository SHALL carry a root `SECURITY.md` that names the supported branch and directs vulnerability reports to GitHub's private vulnerability reporting rather than a public issue, and names no personal email address.

#### Scenario: A reader checks what the license covers
- **WHEN** a reader opens `README.md` to learn whether the committed card data is MIT-licensed
- **THEN** the `Data And Trademarks` section says the MIT license covers only Grimoire's own code and documentation, names Scryfall as the source of the seed bundle, the bundled symbology file, the iPhone app's symbol images and their lock, and the Scryfall-derived test fixtures, and carries the Fan Content Policy notice

#### Scenario: A reporter finds a vulnerability
- **WHEN** a reporter opens `SECURITY.md`
- **THEN** it directs them to report privately through the repository's GitHub Security tab, names `main` as the only supported branch, and contains no personal email address
