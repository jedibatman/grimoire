## ADDED Requirements

### Requirement: Enlarged Image Viewer On The Phone
The enlarged image viewer, opened from card detail's image, a print row's image on card detail or in Choose Printing, and group detail's image, SHALL cover the whole screen with a shaded backdrop in the app's `backdrop` color, with the screen that opened it showing through the shade, and SHALL show the `large` card image centered over it, as large as fits within a margin, with rounded corners, shown whole and never cropped, loaded through the card image cache with the same placeholder as card detail's image. The viewer MUST NOT draw a panel, a title bar, or a caption with the card's name; the image's own placeholder still names the card. A small close control named "Close Enlarged Image" SHALL sit in a top corner over the shade, inside the safe area, with a touch target of at least 44 points. A tap anywhere outside the image's frame, other than on the close control or in the status bar, whose touches iOS keeps, SHALL close the viewer, whether or not the image is zoomed; a tap on the image MUST NOT close it. Pinching the image SHALL zoom it between 100% and 400% around the pinch, dragging a zoomed image SHALL pan it, and a double tap SHALL zoom to 250% around the tapped point, or back to 100% when zoomed. A zoomed image SHALL stay clipped to the image's frame, so the backdrop around it stays visible. The close control, the VoiceOver escape gesture, and a hardware keyboard's Escape key SHALL each close the viewer. VoiceOver SHALL start on the image, read it by the viewer's title, and read the zoom while the image is zoomed. Opening and closing SHALL fade; under Reduce Motion, a zoom change that does not follow the reader's fingers SHALL take effect at once. Closing SHALL return to the screen that opened it as it was, keeping that screen's action notice.

#### Scenario: Close by tapping outside the image
- **WHEN** the reader taps Lightning Bolt's image on card detail and then taps the shade below the card
- **THEN** the viewer closes and card detail shows as before

#### Scenario: A tap on the image keeps it open
- **WHEN** the viewer is open and the reader taps the image once, at its center or near its edge
- **THEN** the viewer stays open

#### Scenario: Pinch to zoom
- **WHEN** the reader pinches outward on the image
- **THEN** the image grows around the pinch, up to 400%, stays inside its frame, can be dragged to see its other parts, and VoiceOver reads its zoom, such as "Zoomed to 250%"

#### Scenario: Close while zoomed
- **WHEN** the image is zoomed and the reader taps the shade outside the image
- **THEN** the viewer closes

#### Scenario: Double tap
- **WHEN** the reader double taps the unzoomed image, then double taps it again
- **THEN** the image zooms to 250% around the tapped point, then returns to 100%

#### Scenario: Close without tapping outside
- **WHEN** a VoiceOver user opens the viewer
- **THEN** VoiceOver starts on the image and reads its title, and the Close Enlarged Image button or the two-finger escape gesture closes the viewer

#### Scenario: The undo notice survives the viewer
- **WHEN** the reader adds a copy on card detail, which shows an Undo notice, then opens and closes the viewer
- **THEN** the Undo notice is still shown

#### Scenario: Over Choose Printing
- **WHEN** the reader taps a print's image in Choose Printing and then taps the shade
- **THEN** the viewer covers the whole screen while open, and after it closes the Choose Printing sheet is still open with nothing chosen

#### Scenario: An image not downloaded
- **WHEN** the phone is offline and the viewer opens on an image that is not cached
- **THEN** the image's frame shows the placeholder with the title and "Image not downloaded.", which can still be zoomed, and the viewer closes as usual
