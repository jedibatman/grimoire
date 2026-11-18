## ADDED Requirements

### Requirement: Catalog Card Presentation Semantics
The system SHALL derive catalog presentation from stored catalog data with the following rules, evaluated against the current UTC date at request time:

- **Release status.** A print is released when its release date is on or before the current UTC date; otherwise, and when it has no release date, it is a preview. A search summary takes its release date and status from its displayed print, or from the concept's stored provider data when it has no displayed print. Oracle detail takes them from the concept's stored provider data, which import copies from the featured print.
- **Special prints.** A print is special when its set type is `art_series` or `memorabilia`, its layout is `art_series`, its set name contains "art series" in any letter case, or its type line, Oracle text, and mana cost are all blank and its layout is `art_series` or `token`. The same rule MUST decide print grouping. On the target application, it MUST also decide every reported special-print flag.
- **Standard family.** Reads report each print's stored standard-family flag, its standard release root, and each concept's stored standard-family print count. Import derives them by walking the set's parent chain to a `core` or `expansion` root.
- **Humanizing.** A provider value is humanized by splitting it on underscores and whitespace, upper-casing the first letter of each word, lower-casing the rest of the word, and joining the words with spaces.
- **Treatment labels.** A print's treatment labels are, in order and without duplicates, each humanized:
  - its first promotion type;
  - its first frame effect;
  - its provider finish list, deduplicated in provider order, as one value or all values joined by " / " (omitted when the provider has no finish list);
  - its layout, unless the layout is `normal` or `transform`.
- **Available finishes.** These come from the stored nonfoil, foil, and etched availability flags in that order. When no flag is set, the provider finish data is used instead.
- **Legalities.** Exactly thirteen formats are listed, in this order: Standard, Alchemy, Pioneer, Historic, Modern, Brawl, Legacy, Timeless, Vintage, Pauper, Commander, Penny, and Oathbreaker. A format the provider omits is not legal. The display status is Legal, Not legal, Restricted, Banned, or the humanized provider value.
- **Symbols.** Mana costs and Oracle text are tokenized on brace-delimited symbols against a versioned, checked-in copy of the Scryfall symbology metadata.
  - A known symbol's token carries that symbol's metadata.
  - An unknown symbol's token carries the symbol, its own text as the English description, mana representation, and no image or mana value.
  - An empty color identity is presented as the single colorless symbol.
- **Oracle text.** Oracle text is split into lines that keep interior blank lines and trim leading and trailing blank lines. The scalar Oracle text joins only the non-empty lines.
- **Faces.** A card face takes each missing face field from the card-level value.
- **Images.** Face image data is consulted before card-level data. The preferred sizes are tried in these orders: small, normal, large for thumbnails; normal, large, small for standard images; and large, normal, small for enlarged images. When none is available the image is `null`. The one exception is a print representation's `image_uri`, which is the print's stored image link.
- **Purchase links.** These are the provider's purchase links exactly as stored. On the target application, they are an empty object when none are stored.
- **Prices.** Raw prices are the stored decimal values. When no price is stored, they come from the provider price data.
- **Price display.**
  - Displayed prices use one currency group per print. For `en-GB` it is EUR when any EUR price exists, otherwise USD. For other locales it is USD when any USD price exists, otherwise EUR.
  - The display object contains only the chosen group's non-null prices. Every other key, including `tix`, is absent, and the object is empty when no USD or EUR price exists.
  - Values are rounded half up to two decimals, with comma thousands separators and a `$` (en-US), `US$` (en-GB), or `€` prefix.
- **Date display.** Dates display as `Jul 16, 2010` for `en-US` and `16 Jul 2010` for `en-GB`, without zero-padding the day.

#### Scenario: A print is released today
- **WHEN** a print's release date equals the current UTC date
- **THEN** it is presented as released, and a print dated tomorrow is presented as a preview

#### Scenario: A blank token print is grouped as special
- **WHEN** a print has layout `token` and blank type line, Oracle text, and mana cost
- **THEN** it appears among the special prints, and on the target application every representation of it reports itself as special

#### Scenario: A print has several treatments
- **WHEN** a print has promotion types, frame effects, a provider finish list of `nonfoil` and `foil`, and the `adventure` layout
- **THEN** its treatment labels are the first humanized promotion type, the first humanized frame effect, `Nonfoil / Foil`, and `Adventure`, in that order without duplicates

#### Scenario: A format is absent from provider legalities
- **WHEN** the provider legality data omits Oathbreaker
- **THEN** the thirteen-row legality list still contains Oathbreaker as not legal

#### Scenario: Oracle text contains symbols and blank lines
- **WHEN** Oracle text contains a known brace-delimited mana symbol, an unknown brace-delimited symbol, and an interior blank line
- **THEN** the presentation contains a symbol segment carrying the known symbol's metadata, a symbol segment carrying the unknown-symbol defaults, a blank line in position, and no leading or trailing blank line

#### Scenario: Only EUR prices exist for a US-English reader
- **WHEN** an `en-US` reader views a print whose only stored prices are EUR prices
- **THEN** the displayed prices are the non-null EUR values with a `€` prefix, no USD key is present, and the raw price values remain unchanged

#### Scenario: A British-English reader views a dual-priced print
- **WHEN** an `en-GB` reader views a print with both USD and EUR prices
- **THEN** only the EUR prices are displayed and the release date reads day, abbreviated month, then year

#### Scenario: A print has no image at any size
- **WHEN** neither the print's faces nor its card-level provider data has a small, normal, or large image
- **THEN** thumbnail and enlarged images are `null`, while the print representation's `image_uri` still reports its stored image link, which may also be `null`
