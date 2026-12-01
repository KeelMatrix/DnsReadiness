# Changelog

Changes affecting package consumers are recorded here.

## [Unreleased]

### Added

- Wait for exact DNS-01 TXT observations from every discovered nameserver and inspect per-route evidence when validation must wait.
- Caller names and discovered CNAME or nameserver targets accept hyphens only inside a label on every platform.
