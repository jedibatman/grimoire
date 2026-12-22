## Context

The phone's enlarged image viewer came with `add-ios-catalog-and-collection` (its Decision 6) and gained print thumbnails as openers in `add-ios-symbol-and-print-images` (its Decision 5). On 12/17/2026 the owner asked for it to feel like a modal: "tapping a print image should make it more like a modal with a shaded backdrop.. it would also be nice to be able to pinch-to-zoom on the image and then tapping outside of the image should dismiss the print." The owner split the phone feedback into four changes; this is the image viewer one.

What exists today:

- **The viewer.** `src/ios/Grimoire/Search/ImageViewer.swift` is a `NavigationStack` holding `CardImageView(url:placeholderName:)` with `Padding.panel` on `Color.grimoire.bg`, the title as the inline navigation title, and a Done button (`.confirmationAction`) that calls `dismiss()`. The image cannot zoom.
- **Openers.** Card detail (`Search/CardDetailView.swift:68-70`) presents it with `.fullScreenCover(item: $viewedImage)`, set by the top image (the representative print's `large` image, titled with the card name) and by each print row's thumbnail (`ViewedImage.print`, `Components/PrintThumbnail.swift:9-19`, titled `{card name}, {SET} #{number}`). Choose Printing (`Collection/ChoosePrintingSheet.swift:71-72`) does the same from inside its sheet. Group detail (`Collection/GroupDetailView.swift:87-88`) uses `.fullScreenCover(isPresented: $viewingImage)` with the group print's `large` image and the group's name.
- **Images.** `CardImageView` loads through the image cache only when shown, aspect-fit at 488:680, never cropped, with a `.full` placeholder that shows the name and, offline, "Image not downloaded." Under the UI test switch the app is offline, so every viewer in a UI test shows that placeholder.
- **The undo guarantee.** Card detail's `.onDisappear` dismisses its Add One toast. `SearchTests.testTheImageViewerKeepsTheUndoToast` (`src/ios/GrimoireUITests/SearchTests.swift:78-98`) proves that opening and closing the viewer does not fire it.
- **UI tests that close with Done.** `SearchTests.swift:94-96` and `SymbolsAndPrintsTests.swift:95-98` and `:168-171` find the viewer as `navigationBars[title].buttons["Done"]`.
- **The web.** `src/frontend/src/features/catalog/CatalogImageDialog.vue` is a native `dialog` over `--backdrop`: a `--surface` panel, 1px `--border`, `--radius-lg`, `--elevation-overlay`, `--pad-panel`, at most `min(100% - 2rem, 34rem)` wide, with a header (the face name as heading, the print line) and a button named "Close Enlarged Image", then the image with `--radius-card`. It closes on Escape; it does not close on a backdrop click and does not zoom. The phone does not copy this panel (Decision 2).
- **Tokens.** `Color.grimoire.backdrop` is `rgb(20 18 24 / 45%)` light and `rgb(10 9 14 / 70%)` dark. `Motion.fast` is `.easeOut(duration: 0.15)`. The toast already fades instead of sliding under Reduce Motion (`Components/ToastHost.swift`).

## Goals / Non-Goals

**Goals:** the card image alone, centered over the backdrop, for every opener; tap outside to close; pinch, pan, and double-tap zoom; closing that works without tapping outside (VoiceOver, keyboard); the title kept for VoiceOver; Reduce Motion respected; the undo guarantee kept; the image's loading and placeholder unchanged.

**Non-Goals:** card detail's layout, its print row tap ("Show That Print"), and its add labels (sibling changes `improve-ios-card-detail` and `shorten-ios-add-labels`); swipe to close; a face selector for double-faced cards (the phone shows the front face, as today); zoom for VoiceOver users beyond the system's own Zoom feature; a caption with the card's name on the viewer; the web's dialog; events; anything in a package.

## Decisions

### Decision 1: A clear full-screen cover, presented without the system slide (12/17/2026)

The viewer stays a `.fullScreenCover`, with `.presentationBackground(.clear)`, so the opener shows through the shade. An overlay was the alternative and does not work: Choose Printing is itself a sheet, and an overlay inside it would shade only the sheet, while one at the root would sit under the sheet. A cover also keeps the undo guarantee as today, since the opener stays in the hierarchy (a clear cover keeps the presenting view on screen).

The system's slide-up would carry the shade up with the image, so the cover is presented and dismissed in a transaction with `disablesAnimations = true`, and the viewer fades itself in and out (Decision 5). One modifier does this for all three openers, `View.imageViewer(item: Binding<ViewedImage?>)` (Interfaces Produced): it mirrors the opener's binding into its own state inside the no-animation transaction, so openers keep setting `viewedImage` as they do today.

If the no-animation transaction does not suppress the slide on iOS 27, the modifier uses the fallback presenter instead (Interfaces Produced): a `UIHostingController` holding the same `ImageViewer`, with `modalPresentationStyle = .overFullScreen`, `modalTransitionStyle = .crossDissolve`, and a clear view background, presented and dismissed with `animated: false` from the topmost view controller above the opener, so the viewer's own fade is still the only animation. Either path meets the spec; task 3.6 records which one shipped. Group detail moves from `viewingImage: Bool` to `viewedImage: ViewedImage?`, set to `ViewedImage(url: print.imageURL(.large), title: group.name)`, so its viewer is built the same way.

### Decision 2: The card alone over a tappable backdrop (owner, 12/17/2026)

The owner's answer on the plan approval page: "not sure why a panel is even necessary... the card is why the user is tapping". So there is no panel, title bar, or drawn title: the card image is centered over the shade, as large as fits with a safe margin, and a small Close button sits in the top trailing corner (Global Constraints, Layout). This departs from the web's `CatalogImageDialog`, which keeps its panel.

The owner's "tapping outside of the image" is followed literally. The backdrop is a full-screen layer under the image and the Close button, with a single-tap gesture that closes, so a tap anywhere outside the card image's frame (above, below, beside it, or in the margin) closes the viewer, except in the status bar, whose touches iOS keeps. The image's frame is hit-testable over its whole rectangle (`contentShape`) and has no single-tap action, only a double tap (Decision 3), so a single tap on the image does nothing and the backdrop's tap has no double tap to wait for.

### Decision 3: Zoom stays inside the image's frame (12/17/2026)

Pinch zooms between 100% and 400% around the pinch's start point; a one-finger drag pans a zoomed image; once a pinch starts, the drag's translation is ignored until every finger lifts, so the pinch's moving centroid does not also pan the image (Global Constraints, During a gesture); a double tap zooms to 250% around the tapped point, or returns to 100% from any zoom. The image is clipped to its own frame (rounded by `Radius.card`), so zooming never covers the backdrop: a tap on the shade closes the viewer at any zoom, and there is no second rule for "what closes when zoomed". A pinch that ends below 101% settles to exactly 100%. Panning is clamped so the image's edges never come inside the frame. The geometry is a value type, `ImageZoom` (Interfaces Produced), so it is unit-tested without a gesture.

Zoom applies to whatever the frame shows, the image or its placeholder. Zooming a placeholder is harmless, and it lets the UI tests, which run offline, drive the real gestures.

`ImageZoom` lives in the app target beside the viewer, as the screen models `CardDetailModel` and `ToastCenter` do: it is the view's gesture state in CoreGraphics types, used by one view, and belongs to no package's domain. It is not a new kind of code for the app target.

### Decision 4: Closing without the backdrop, and what VoiceOver reads (12/17/2026)

VoiceOver users cannot aim a tap at the shade, so the viewer keeps a visible Close button, an `xmark` icon read "Close Enlarged Image", the web's name for the same control. The viewer's root container carries `.accessibilityAddTraits(.isModal)` and handles the VoiceOver escape gesture (`.accessibilityAction(.escape)`), as `ToastHost` puts its actions on its container, and the Close button carries `.keyboardShortcut(.cancelAction)`, so a hardware keyboard's Escape key closes it. The backdrop is hidden from VoiceOver.

There is no caption with the card's name; only the image's own placeholder names the card, as everywhere else. The image area is one element with the image trait, read by its title as today (the image's label, or the placeholder's lines, which name it), and, when zoomed, the value "Zoomed to {n}%". VoiceOver focus moves to the image when the viewer appears, and the image comes before the Close button in reading order.

### Decision 5: Motion (12/17/2026)

Opening fades the backdrop, the image, and the Close button in together with `Motion.fast`; closing fades them out, then dismisses the cover without animation. A fade is not motion, and the toast already fades under Reduce Motion, so the fades run for every reader. A double tap's zoom and a pinch's settle to 100% animate with `Motion.fast`, and under Reduce Motion take effect at once. Pinch and pan follow the fingers and never animate.

### Decision 6: Tests (12/17/2026)

- `GrimoireTests/Search/ImageZoomTests.swift` covers the geometry (task 2.1).
- `GrimoireUITests/ImageViewerTests.swift`, new, covers backdrop closing, taps that do not close (on the image's center and on its own edge area), pinch and double-tap zoom with closing while zoomed, the Close button, the Escape key, and group detail's viewer (task 3.1). The pinch test uses `XCUIElement.pinch(withScale:velocity:)` on the image area and reads its accessibility value; a missing and an empty value both mean 100%. Each closing test waits for the Close button to go before checking the screen underneath.
- `SearchTests.testTheImageViewerKeepsTheUndoToast` keeps its name and its Add One steps, and closes the viewer by tapping the backdrop, the new main path. The two `SymbolsAndPrintsTests` checks find the viewer by the `enlarged image` element's label, which holds the title, and close it with the Close button on card detail and with the backdrop over Choose Printing, which proves the sheet stays open. Task 3.6's screenshot shows that the cover shades the whole screen from inside a sheet.
- New tests find the viewer by identifier and by the Close button, not by the top image's title, because `improve-ios-card-detail` may change what the top image opens.

### Decision 7: One contributor, one branch (12/17/2026)

One contributor builds groups 2 to 4 in order on `change/improve-ios-image-viewer/a`. The change is small and its files are a chain (the zoom type, then the viewer, then its tests).

## Global Constraints

### Strings And Identifiers

| Name | Value | Where |
| --- | --- | --- |
| Close button's accessibility label | `Close Enlarged Image` | `ImageViewer.closeLabel` |
| Close button's image | SF Symbol `xmark` | |
| Image area's identifier | `enlarged image` | `ImageViewer.imageIdentifier` |
| Zoom value | `Zoomed to {n}%`, `n` the scale times 100 rounded to a whole number; none at 100% | `ImageZoom.accessibilityValue` |

The title is `ViewedImage.title` as the opener gives it, unchanged; it is the image's accessible label and is never drawn as a caption (the `.full` placeholder still shows it, as `CardImageView` does today). The placeholder text ("Image not downloaded.") is `CardImageView`'s.

### Zoom Values

`ImageZoom.maxScale` 4; `ImageZoom.doubleTapScale` 2.5; `ImageZoom.settleThreshold` 1.01. Minimum scale 1.

The image area scales its content about its center by `scale`, then offsets it by `offset`, in that order (`.scaleEffect(scale)` then `.offset(offset)`). For a frame of size `w × h`, a point `q` measured from the frame's center shows the content point `p = (q − offset) / scale`.

- **Magnify** around an anchor `a` (frame coordinates, origin top-left): `q = a − center`; new scale `s' = clamp(start.scale × magnification, 1…4)`; new offset `o' = q − s' × (q − start.offset) / start.scale`, then clamped.
- **Clamp:** `|o'.width| ≤ (s' − 1) × w / 2` and `|o'.height| ≤ (s' − 1) × h / 2`. At scale 1 the offset is zero.
- **Pan:** offset `start.offset + translation`, clamped at `start.scale`.
- **Toggle** at a point: zoomed → `ImageZoom()`; unzoomed → magnify around the point to 2.5.
- **Settle:** scale below 1.01 → `ImageZoom()`; otherwise unchanged.
- **During a gesture** (`MagnifyGesture().simultaneously(with: DragGesture())`) the view keeps a saved start zoom and a `pinched` flag, both cleared when the sequence ends. While no pinch has begun, it sets `zoom = .panned(start, by: translation, in: size)` (a one-finger pan). When the pinch part first appears, it replaces the saved start with the current zoom (keeping any pan so far), sets `pinched`, and from then on sets `zoom = .magnified(start, by: magnification, around: startLocation, in: size)`, ignoring the drag part until every finger lifts. On end it settles (animated per Decision 5) and forgets the start and the flag.

### Layout

- **Root container:** a `ZStack` of the backdrop, the image area, and the Close button; `.accessibilityElement(children: .contain)`, `.accessibilityAddTraits(.isModal)`, and `.accessibilityAction(.escape)` that closes.
- **Backdrop:** `Color.grimoire.backdrop`, ignoring the safe area, hidden from VoiceOver, closing on a single tap. Everything on screen outside the image's frame and the Close button is backdrop.
- **Close button:** in the top trailing corner of the safe area, inset `Spacing.sm` from its top and trailing edges; the `xmark` glyph at a fixed 15-point semibold size that does not grow with Dynamic Type (the circle and target are fixed too), with `.accessibilityShowsLargeContentViewer()` so a long press at accessibility text sizes shows it large, `Color.grimoire.textStrong`, on a 32-point `Color.grimoire.surface` circle so it reads on the shade in light and dark; a `Size.controlHeight` (44-point) square hit area; borderless; the close label; `.keyboardShortcut(.cancelAction)`.
- **Image area:** `CardImageView(url: viewed.url, placeholderName: viewed.title)` with the `.full` style, at `CardImageView.aspectRatio`, aspect-fit and centered in the safe area inset `Spacing.lg` (16 points) on the leading, trailing, and bottom edges and `Size.controlHeight + Spacing.sm` on the top, so it is as large as fits and never sits under the Close button. It keeps the card's rounded corners: the frame is clipped to `Radius.card`, the radius `CardImageView`'s placeholder already uses. The modifier order is fixed so the gestures see the unscaled frame's coordinates: `CardImageView` → `.scaleEffect(zoom.scale)` → `.offset(zoom.offset)` → the aspect-fit frame → `.clipShape(RoundedRectangle(cornerRadius: Radius.card))` → `.contentShape(Rectangle())` → the double-tap and magnify-and-drag gestures → `.onGeometryChange(for: CGSize.self) { $0.size } action: { frameSize = $0 }`, which gives the `size` every `ImageZoom` call takes and also fits the zoom to a new size → one accessibility element (`children: .combine`) with the image trait, the image identifier, the zoom value, the VoiceOver focus binding, and `.accessibilitySortPriority(1)`.

## Interfaces Consumed

- `ViewedImage` (`Components/PrintThumbnail.swift:9-19`): `url: URL?`, `title: String`, `id: String`, and `ViewedImage.print(_:cardName:)`. Unchanged.
- `CardImageView(url:placeholderName:style:)` and `CardImageView.aspectRatio` (`Components/CardImageView.swift`). Unchanged.
- Design tokens: `Color.grimoire.backdrop`, `.surface`, `.textStrong`; `Spacing.sm`, `Spacing.lg`; `Radius.card`; `Size.controlHeight`; `Motion.fast`.
- SwiftUI on iOS 27: `fullScreenCover(item:)`, `presentationBackground(_:)`, `Transaction.disablesAnimations`, `withAnimation(_:_:completion:)`, `MagnifyGesture` (`magnification`, `startLocation`), `DragGesture`, `SpatialTapGesture(count:)`, `AccessibilityFocusState`, `accessibilityAction(.escape)`, `keyboardShortcut(.cancelAction)`, `accessibilityShowsLargeContentViewer()`, `accessibilityReduceMotion`, `onGeometryChange(for:of:action:)`; for the fallback only, UIKit's `UIHostingController` and `UIViewControllerRepresentable`.

## Interfaces Produced

### `src/ios/Grimoire/Search/ImageZoom.swift`

```swift
/// The enlarged image's zoom: a scale about the frame's center, then an offset.
struct ImageZoom: Equatable, Sendable {
    static let maxScale: CGFloat = 4
    static let doubleTapScale: CGFloat = 2.5
    static let settleThreshold: CGFloat = 1.01

    let scale: CGFloat
    let offset: CGSize

    init(scale: CGFloat = 1, offset: CGSize = .zero)

    var isZoomed: Bool { scale > 1 }
    /// "Zoomed to {n}%" when zoomed; nil at 100%.
    var accessibilityValue: String? { get }

    static func magnified(_ start: ImageZoom, by magnification: CGFloat, around anchor: CGPoint, in size: CGSize) -> ImageZoom
    static func panned(_ start: ImageZoom, by translation: CGSize, in size: CGSize) -> ImageZoom
    func toggled(at point: CGPoint, in size: CGSize) -> ImageZoom
    func settled() -> ImageZoom
}
```

### `src/ios/Grimoire/Search/ImageViewer.swift`

```swift
struct ImageViewer: View {
    static let closeLabel = "Close Enlarged Image"
    static let imageIdentifier = "enlarged image"

    /// `onClose` runs after the fade out; the presenter removes the cover without animation.
    init(viewed: ViewedImage, onClose: @escaping () -> Void)
}

extension View {
    /// Presents the enlarged image viewer for `item` over a shaded backdrop, without the
    /// system's slide, and sets `item` to nil when it closes.
    func imageViewer(item: Binding<ViewedImage?>) -> some View
}
```

`imageViewer(item:)` is a private `ViewModifier` holding `@State presented: ViewedImage?`. On a change of `item.wrappedValue?.id` it sets `presented = item.wrappedValue` inside a transaction with `disablesAnimations = true`. It presents `.fullScreenCover(item:)` over a binding that reads `presented` and, when set to nil, also sets `item` to nil; the cover's content is `ImageViewer(viewed:onClose:)` with `.presentationBackground(.clear)`, and `onClose` sets `item` to nil. `ImageViewer` closes at most once (a `closing` flag), from the backdrop, the Close button, the escape action, or the keyboard shortcut.

**Fallback presenter** (Decision 1), used only if the builder finds the transaction does not suppress the slide: the same modifier, keeping its public signature, places a zero-size `UIViewControllerRepresentable` anchor in the opener and, on the same `item` changes, presents from the anchor's topmost presented view controller (so it works from inside the Choose Printing sheet) a `UIHostingController` whose root is `ImageViewer(viewed:onClose:)` with the opener's `AppModel` in the environment (`CardImageView` reads it), `modalPresentationStyle = .overFullScreen`, `modalTransitionStyle = .crossDissolve`, `view.backgroundColor = .clear`, presented with `animated: false`; `onClose` sets `item` to nil and the modifier dismisses it with `animated: false`. `.overFullScreen` keeps the opener in the hierarchy, as the clear cover does. Nothing else in the design changes.

### Openers

- `CardDetailView` and `ChoosePrintingSheet`: `.fullScreenCover(item: $viewedImage) { … }` becomes `.imageViewer(item: $viewedImage)`.
- `GroupDetailView`: `@State private var viewingImage = false` becomes `@State private var viewedImage: ViewedImage?`; the image button sets `viewedImage = ViewedImage(url: print.imageURL(.large), title: group.name)`; `.fullScreenCover(isPresented:)` becomes `.imageViewer(item: $viewedImage)`.

## Coordination

- **Spec.** This change adds one requirement and modifies none. "Print Images In Print Lists" (owned by `shorten-ios-add-labels`) says a thumbnail tap opens "the enlarged viewer" with the print's `large` image, and "Collection And Search Tabs" (same owner) lists "an enlarged image viewer"; both stay true, so neither needs a fix. "Card Detail On The Phone" (owned by `improve-ios-card-detail`) does not mention the viewer.
- **`CardDetailView.swift`** (shared with both siblings): this change edits only the presenter line. `improve-ios-card-detail` may change what the top image's `ViewedImage` holds ("Show That Print"); it keeps setting `viewedImage` and keeps the `card image` identifier, and the viewer shows whatever it is given.
- **`SearchTests.swift` and `SymbolsAndPrintsTests.swift`** (shared with both siblings): this change edits only the lines that open and close the viewer, and adds a private backdrop helper in each. `shorten-ios-add-labels` renames the Add One steps in the same tests (and may rename `testAPrintsImageOpensTheViewerAndAddOneStillAdds`); whichever merges second merges `main` and keeps both edits.
- **`CardDetailTests.swift`** (`src/ios/GrimoireUITests/`, new in `improve-ios-card-detail`): its `testARowsOwnControlsDoNotShowIt` (that change's task 5.1) closes the viewer with "Done". Both changes list the file as shared; the orchestrator tells the card detail writer to move it from owned to shared. Whichever change lands second switches that lookup to the Close Enlarged Image button (task 3.5 here, if this change lands second).
- **`ChoosePrintingSheet.swift` and `GroupDetailView.swift`** are listed as shared, not owned, because the look-and-feel change, not yet written, may restyle them. If a later change owns either, it excludes and shares it.
- **`docs/development/ios.md` and `docs/design/design-system.md`** are shared with several changes; this change edits one sentence in the first and adds one bullet to the second.

## Risks / Trade-offs

- **The no-animation transaction may not suppress the cover's slide on iOS 27.** If it does not, the builder switches the modifier to the fallback presenter (Interfaces Produced), which presents over full screen with no system animation, so the viewer's fade is still the only one and the spec's "Opening and closing SHALL fade" holds. Task 3.6 records which path shipped.
- **XCUITest pinches on a SwiftUI `MagnifyGesture`.** If the simulator's pinch proves flaky across three runs, the pinch test is kept and the builder records the runs; the double-tap test and `ImageZoomTests` still cover zoom. The builder does not replace the pinch with a test-only hook.
- **`typeKey(.escape)` may not reach the app on the iPhone simulator.** If it does not, the builder records it in the Build Record and the test sends Command-period, which iOS delivers as Escape; a real keyboard's Escape joins the owner's phone check. No test-only hook is added. (It did not reach the app; see the Build Record.)
- **The Close button over a busy opener.** The shade sits under it and it has its own surface circle, so it stays legible over any screen.
- **Gestures on a placeholder** zoom an image-shaped box with text. Harmless, and it keeps the offline UI tests real.

## Review Focus

- **Hit testing.** A tap on the image's frame never closes; a tap anywhere else but the Close button and the status bar, whose touches iOS keeps, always closes, zoomed or not; the image's double tap does not delay the backdrop's single tap.
- **The undo guarantee.** No path through the viewer fires card detail's `.onDisappear`.
- **Over a sheet.** From Choose Printing the shade covers the whole screen, and closing leaves the sheet open with nothing chosen.
- **Accessibility.** The root container is modal and its escape action and the keyboard shortcut close; the backdrop is hidden; focus starts on the image; the image is one element with its title and zoom value; touch targets are at least 44 points.
- **Geometry.** The formulas match Global Constraints; clamping keeps the image's edges outside the frame; a pinch never also pans (the drag part is ignored from the pinch's start to the end of the sequence); gestures attach to the unscaled frame.
- **Scope.** Only the files in `write-set.json`; no change to `ViewedImage`, `CardImageView`, card detail's layout, or any label other than the viewer's.

## Assumptions

- The UI test simulator is an iPhone 17-class screen at the default text size, which leaves more than 88 points of shade below the image (about 147 on a 402 × 874 screen; task 3.1's helper asserts it).
- A clear `fullScreenCover` (or the fallback's `.overFullScreen`) keeps the presenting view in the hierarchy on iOS 27, so card detail's `.onDisappear` does not fire. The kept undo test proves it.

## Open Questions For The Owner

None. The owner's words settle the modal, the shade, zoom, and closing by tapping outside; the rest are implementation choices recorded above.

## Owner Approval

The owner answered the plan approval page on 12/17/2026: the recommended design is fine, without the panel (Decision 2, revised). The owner approved the revised plan on 12/17/2026 on the same page (version 4), together with the other three phone feedback changes, and chose to build later. The owner gave the go-ahead to build on 12/22/2026.

## Review Record

| Round | Reviewer | Material findings | Changes |
| --- | --- | --- | --- |
| Plan 1 (12/17/2026) | Independent subagent plan reviewer | Four material, four minor. Material: (1) the slide fallback contradicted the spec's fade; (2) pinch and pan double-counted the pinch's centroid; (3) `improve-ios-card-detail`'s `CardDetailTests.swift` closes the viewer with "Done"; (4) the title tap test could hit the opener's title, still in the element tree. Minor: (5) modal trait and escape on the panel; (6) no Escape key test, no VoiceOver or largest-text check; (7) where gestures attach and where the frame size comes from; (8) closing tests did not wait for the viewer to go, and the double-tap test treated a missing value differently from an empty one | All applied: (1) a UIKit `.overFullScreen` fallback presenter, with task 3.6 recording the path; (2) a one-finger pan only, the drag ignored from a pinch's start until the fingers lift, and "a pinch doesn't drift" in the owner's check; (3) Coordination and the write set share `CardDetailTests.swift`, and task 3.5 switches its lookup if this change lands second; (4) the title's identifier `image viewer title`; (5) to (8) in Decision 4, Layout, task 3.1, and task 3.6. A line for the approval page names the "outside the panel" reading |
| Plan 2 (12/17/2026) | Same reviewer | None. Minor (1): no fallback if `typeKey(.escape)` does not reach the app on the iPhone simulator | Applied: a Risks line has the builder record it and check Escape by hand with a hardware keyboard in task 3.6, with no test-only hook. **No further material findings** |
| Owner answer 12/17/2026: no panel | Repository Owner, on the plan approval page | "not sure why a panel is even necessary... the card is why the user is tapping" | Panel, title bar, drawn title, web-dialog styling, and the `image viewer` and `image viewer title` identifiers removed; the card image centered over the shade with a corner Close button; any tap outside the image's frame closes (Decision 2); the modal trait and escape action moved to the root container; VoiceOver focus starts on the image; tests that tapped the title tap the image's edge area; spec, proposal, tasks, and the design-system bullet updated |
| Plan 3 (12/17/2026) | Same reviewer | Two material, three minor. Material: (1) the spec's "MUST NOT draw ... the card's name" contradicted the `.full` placeholder, which shows the title; (2) the backdrop test's "no static text reads the title" would fail on the opener's heading and navigation title, still in the element tree. Minor: (3) a zoomed image's frame may be reported scaled, so the backdrop helper could tap inside it; (4) the Close glyph grew with Dynamic Type and had no Large Content Viewer; (5) the proposal's Impact omitted `CardDetailTests.swift` | All applied: (1) the spec, Decision 4, and Global Constraints forbid a caption with the card's name and say the placeholder still names it; (2) the assertion is dropped and task 3.6's screenshots cover the no-caption rule; (3) task 3.1's tests record the image's frame before any zoom and pass it to `tapBackdrop`; (4) a fixed 15-point glyph with `.accessibilityShowsLargeContentViewer()`, confirmed by task 3.6's largest-text screenshot; (5) added to Impact |
| Build, group 2 (12/22/2026) | Fresh reviewer, T1, at ec8a2ab8 | None. Minor (2): no test starts a second pinch or drag from a moved image; a NaN magnification would stick | Two assertions added for the first. The second is not guarded: nothing shows `MagnifyGesture` sends NaN. **No further material findings** |
| Build, group 3, round 1 (12/22/2026) | Fresh reviewer, T2, at 586026dd | (1) The backdrop's content shape stops at the safe area, so taps on the shade at the screen's top and bottom edges do not close. Minor (4): a second pinch in one sequence may jump; nothing checks panning, an off-center double tap, or Reduce Motion; the hand check of Escape could be skipped; the commit came before its full test run | (1) Confirmed and fixed, with a test that failed first. The jump joins the phone check; the three behaviors were checked on the simulator; the Escape check is now unconditional; the full run follows the fix |
| Build, group 3, round 2 (12/22/2026) | Same reviewer, at 519e10e8 | None. Minor (1): the spec promises that a tap in the status bar closes the viewer | Reworded with the next row. **No further material findings** |
| Whole branch, round 1 (12/22/2026) | Fresh reviewer, T2, at 519e10e8 | (1) The spec and documents say a tap anywhere on the shade closes, but iOS keeps the status bar's touches; (2) Decision 6 credits a test with proving the whole-screen shade over a sheet. Minor (2): the zoom's offset is not fitted again when the frame's size changes; a stale status line | (1) and (2) reworded; the offset is fitted to a new frame size; the status line updated |
| Whole branch, round 2 (12/22/2026) | Same reviewer, at f9ded6c3 | None. Minor (1): two design sentences still described the old state | Both updated. **No further material findings** |

## Build Record

Built from 12/22/2026 on iOS 27.2 simulators.

**Group 2, zoom geometry.** `ImageZoomTests` failed first ("cannot find 'ImageZoom' in scope"); with `ImageZoom.swift` its 10 tests pass. `pnpm ios:test` passed on iPhone 17: 622 of 622. The review then added one test and one assertion (11 tests, all pass).

**Group 3, viewer.** All seven `ImageViewerTests` failed first against the old viewer ("No Close Enlarged Image button"). The clear cover shipped: a 60 fps recording of card detail's viewer opening and closing shows a fade both ways and no slide, so the fallback presenter was not built. A UI test's Escape does not reach an app on the iPhone simulator: a probe that logged key presses saw "a" and Command-period (delivered as `UIKeyInputEscape`) but no Escape, and Escape did not close a system sheet either, so `testTheEscapeKeyCloses` types Command-period. The gestures' saved start is cleared through a `@GestureState`, so a gesture the system cancels leaves nothing behind.

The review found that the shade did not close the viewer past the safe area; `testTheBackdropClosesTheViewerAtTheScreensEdge` failed, then passed once the gesture moved inside `ignoresSafeArea`. Touches in the status bar's strip, the top 54 points on iPhone 18 Pro, never reach the app: a recognizer on the window saw a tap at 58 points, which closes the viewer, and none at 10, 30, or 45. Checked on the simulator with temporary probes, since removed: a double tap a quarter of the way in keeps that point still, a drag moves the zoomed image, and a double tap's zoom changes in one recorded frame under Reduce Motion and over 6 to 8 without it. With the search field focused in Choose Printing, opening an image takes the focus from the field and shows the image at full size.

Also seen on the simulator: the viewer in light and dark mode, zoomed and not, over Choose Printing with the shade over the whole screen, and at the largest accessibility text size, where the Close glyph keeps its size and only the placeholder shows the card's name. The accessibility tree holds two elements, the image (its title, then its zoom as the value) and the Close Enlarged Image button, in that order; the shade is absent. The accessibility cancel action, which VoiceOver's escape gesture sends, closes the viewer. Not checked: a real keyboard's Escape key, since no tool here could send one, and where VoiceOver's focus first lands; both are on the phone check. `ImageViewerTests` passed three times in full, once each on iPhone 18 Pro, 17e, and 17, at 586026dd, and again in the full runs below.

**Full runs.** `pnpm ios:test` on iPhone 17: 631 of 631 at 519e10e8, and 631 of 631 at f9ded6c3, which holds the final app code and `main` at cc91ee46. `pnpm validate` passed on the second try; the first stopped on one timeout in `quickAdd.test.ts` with the Mac's load near 300. `check:naming`, `check:write-set`, `check:openspec`, `check:docs`, the strict validation of this change, and `git diff --check` pass.
