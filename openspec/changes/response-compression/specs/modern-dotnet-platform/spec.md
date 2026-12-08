## ADDED Requirements

### Requirement: Listed Response Compression
The web host SHALL compress responses with ASP.NET Core's response compression middleware, offering Brotli first and gzip second, on HTTP and HTTPS alike, only for requests whose percent-decoded path starts, by whole segment and ignoring letter case, with one of `/app-assets/assets`, `/app-api/collection/cards`, `/app-api/decks`, `/app-api/catalog/mtg/cards`, or `/app-api/playtests/sessions`. Every other response MUST be sent without a content coding, whatever the client's `Accept-Encoding`. A route whose responses carry a credential MUST NOT be added to the list.

#### Scenario: A listed response is compressed when the client asks
- **WHEN** a client requests a hashed bundle or a listed data route with `Accept-Encoding: br, gzip`, then with `Accept-Encoding: gzip`, then with no `Accept-Encoding`
- **THEN** the responses carry `Content-Encoding: br`, then `gzip`, then no content coding, and each compressed body decodes to the plain bytes

#### Scenario: A secret-bearing response stays plain
- **WHEN** a client that sends `Accept-Encoding: br, gzip` reads the antiforgery token or exchanges a code at `/oauth/token`
- **THEN** each response is sent without a content coding
