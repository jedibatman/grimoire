## ADDED Requirements

### Requirement: Application Icons
The release shell SHALL identify Grimoire with icons made from the Repository Owner's Grimoire emblem art: a 32-pixel and a 192-pixel PNG `icon`, a 180-pixel PNG `apple-touch-icon`, and a web app manifest. The manifest SHALL be served as `application/manifest+json`, SHALL name the app "Grimoire", start at `/`, and declare the `browser` display mode, and SHALL list a 192-pixel and a 512-pixel PNG icon with their sizes. Every icon and manifest URL the shell or the manifest names MUST be a content-hashed file beneath `/app-assets/assets/` that ASP.NET Core serves with immutable caching.

#### Scenario: The browser tab shows the emblem
- **WHEN** a browser loads the release shell
- **THEN** its head links a 32-pixel and a 192-pixel PNG icon, and each URL serves a PNG of that size with immutable caching

#### Scenario: A phone adds Grimoire to its home screen
- **WHEN** a client reads the shell's `apple-touch-icon` and its manifest
- **THEN** the touch icon is a 180-pixel PNG, and the manifest names "Grimoire", starts at `/`, declares the `browser` display mode, and lists 192-pixel and 512-pixel PNG icons whose URLs serve PNGs of those sizes with immutable caching
