# Changelog

Changes affecting package consumers are recorded here.

## [Unreleased]

### Added

- Wait for exact DNS-01 TXT observations from every discovered nameserver and inspect per-route evidence when validation must wait.
- Read the latest partial discovery alongside the last complete owner and zone. A prohibited address stops further lookups, and an interrupted direct route retains its last attempted transport.
- See a changed alias even when a zone or nameserver lookup discovers it. The result clears TXT observations from the superseded path.
- Receive a typed reason for conflicting discovery aliases. Caller cancellation and the overall deadline apply to every terminal result.
- Caller names and discovered CNAME or nameserver targets accept hyphens only inside a label on every platform.
- Use the `net8.0` or `netstandard2.0` assembly on the [tested .NET hosts](README.md#compatibility-and-examples).
- The .NET Standard 2.0 asset requires System.Text.Json 10.0.16 or later. [Dependency notices](THIRD-PARTY-NOTICES.md)
