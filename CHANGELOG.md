# Changelog

Changes affecting package consumers are recorded here.

## [Unreleased]

## [0.1.0] - 2026-12-13

### Added

- Use [`DnsReadinessChecker.WaitAsync`](README.md#quick-start) to wait for an exact DNS-01 TXT match at every discovered authoritative nameserver before requesting ACME validation.
- `Ready` requires a second discovery to confirm the same CNAME path, zone, nameservers and addresses.
- Cancel the wait at any time or [inspect the available nameserver and endpoint evidence](README.md#reading-the-result) when the wait times out.
- Direct TXT queries require [public unicast addresses](SECURITY.md#dns-trust-and-destinations) by default, with exceptions for individual addresses you explicitly allow.
- Supplied and discovered DNS names allow hyphens only inside labels on every platform.
- The package targets [`net8.0` and `netstandard2.0`](README.md#compatibility-and-examples), with [System.Text.Json 10.0.16 or later](THIRD-PARTY-NOTICES.md) required for .NET Standard 2.0.
