## Why

The owner's phone check on 12/17/2026 asked for a better enlarged image: "tapping a print image should make it more like a modal with a shaded backdrop.. it would also be nice to be able to pinch-to-zoom on the image and then tapping outside of the image should dismiss the print."

Today `src/ios/Grimoire/Search/ImageViewer.swift` is a full-screen sheet that slides up: a navigation bar with the title and a Done button over an opaque background, and an image that cannot zoom. Card detail (its image and each print thumbnail), Choose Printing, and group detail each present it with `.fullScreenCover`. The web's enlarged image, `CatalogImageDialog.vue`, is a dialog panel over the `--backdrop` shade.

**Status: approved by the owner 12/17/2026 (plans page version 4); built, reviewed, and merged into `main` 12/22/2026; archived; checked by the owner on their phone 12/23/2026.**

## What Changes

- **The card alone over a shaded backdrop.** The viewer fades in over `Color.grimoire.backdrop`, with the screen that opened it showing through. The card image is centered on the shade, as large as fits with a margin and with rounded corners, loaded and placeheld as today. There is no panel or title bar and no caption names the card (the owner's answer of 12/17/2026: "the card is why the user is tapping"); VoiceOver reads the image by its title. A small Close button sits in a top corner.
- **Tap outside to close.** A tap anywhere outside the card image closes the viewer, zoomed or not, except in the status bar, whose touches iOS keeps. A tap on the image does not.
- **Zoom.** Pinch zooms the image from 100% to 400% around the fingers; a zoomed image pans by dragging; a double tap zooms to 250% around the tapped point, or back to 100%. The zoomed image stays inside its frame, so the backdrop is always there to tap.
- **Accessible closing.** The Close button (read "Close Enlarged Image", the web's name), the VoiceOver escape gesture, and a hardware keyboard's Escape key close it. VoiceOver starts on the image and reads the zoom when zoomed. Zoom changes that are not the reader's own pinch or pan jump instead of animating under Reduce Motion.
- **One presenter.** A `.imageViewer(item:)` modifier replaces the three `.fullScreenCover` call sites; group detail moves from a flag to a `ViewedImage`.
- **Tests.** A unit test of the zoom geometry; new UI tests for backdrop closing, pinch and double-tap zoom, and group detail; the existing UI tests that close the viewer with its navigation bar's Done button use the new controls, and the undo-notice guarantee keeps its test.

## Capabilities

### New Capabilities

<!-- None. -->

### Modified Capabilities

- `ios-application`: adds "Enlarged Image Viewer On The Phone". No existing requirement is modified.

## Impact

- **App:** `src/ios/Grimoire/Search/ImageViewer.swift` (rewritten), new `src/ios/Grimoire/Search/ImageZoom.swift`, and the presenter line in `Search/CardDetailView.swift`, `Collection/ChoosePrintingSheet.swift`, and `Collection/GroupDetailView.swift`.
- **Tests:** new `src/ios/GrimoireTests/Search/ImageZoomTests.swift` and `src/ios/GrimoireUITests/ImageViewerTests.swift`; edits to `SearchTests.swift` and `SymbolsAndPrintsTests.swift`, and to `CardDetailTests.swift` (from `improve-ios-card-detail`) if that change lands first.
- **Docs:** `docs/design/design-system.md` (an iPhone Mapping bullet) and `docs/development/ios.md` (the UI test list).
- **Unchanged:** card detail's layout and add labels (sibling changes `improve-ios-card-detail` and `shorten-ios-add-labels`), `ViewedImage`, `CardImageView`, the image cache, the web app, events, schema, and dependencies.
