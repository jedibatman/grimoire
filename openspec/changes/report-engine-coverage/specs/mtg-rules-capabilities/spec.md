## ADDED Requirements

### Requirement: Support Manifest Face Reasons For Callers
The rules library's parsed support manifest SHALL expose, read-only and for each face of each row, the face's reasons as the committed manifest records them: the reason code, the capability or none, the detail or none, and the UTF-16 start and end or none, in file order, each on the face where the manifest records it, so a reason the manifest repeats on every face appears on every face. A reason that is not well formed SHALL make the manifest malformed. Exposing face reasons SHALL NOT change parsing, `SupportManifest.Assess`, `CapabilityBundle.Decide`, any tier, outcome, bundle, digest, or version, and the library SHALL still not read the manifest file itself.

#### Scenario: A caller reads a face's reasons
- **WHEN** a caller parses the committed manifest and reads the faces of a row whose face 0 carries a `not_lowerable` reason naming a capability and an `unmapped_span` reason with a span
- **THEN** face 0 lists both reasons with the same code, capability, detail, start, and end as the file, in the file's order

#### Scenario: Face reasons change no support
- **WHEN** the support manifest tests and the playtest walks run after face reasons are exposed
- **THEN** they pass unchanged, and every card's tier and every bundle's support are the same as before
