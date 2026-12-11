# KeelMatrix.DnsReadiness

![Status: Unreleased](https://img.shields.io/badge/Status-Unreleased-yellow)

Check whether expected DNS-01 TXT values are visible at every discovered authoritative nameserver, with bounded waiting and per-server evidence.

> [!IMPORTANT]
> This project is currently under active development and has not yet
> been released. The NuGet package is not available at this time.
> Installation instructions are provided in anticipation of the first
> public release.

## Installation (Coming Soon)

Install version 0.1.0 using `dotnet add package KeelMatrix.DnsReadiness --version 0.1.0`.

## Quick start

Use the checker between publishing your TXT record and asking your ACME client to validate. **EveryDiscoveredNameserver** means each nameserver in one discovery view returned the expected bytes in an authoritative response. A second discovery must confirm the same CNAME path, zone, nameservers and addresses. The observations span a time interval. Your certificate authority can see a different delegation or cached value. Keep your application's existing challenge failure handling.

```csharp
using System.Net;
using KeelMatrix.DnsReadiness;

var options = new DnsReadinessOptions(
    new IPEndPoint(IPAddress.Parse(configuration.BootstrapDnsAddress), 53))
{
    Timeout = TimeSpan.FromMinutes(2)
};
var checker = new DnsReadinessChecker(options);

// Publish the record with your existing provider before starting this wait.
DnsReadinessResult result =
    await checker.WaitAsync(owner, dns01Value, cancellationToken);

if (result.Outcome == DnsReadinessOutcome.Ready)
{
    await existingAcmeChallenge.ValidateAsync();
}
else
{
    HandleNotReady(result);
}
```

The host selects a trusted recursive DNS endpoint and supplies the already-computed owner and value. DNS writes, ACME credentials, challenge submission and certificate renewal belong to the host. You can reuse the checker across concurrent calls. It snapshots configuration at construction.

## Inputs and discovery

Supply the absolute ASCII challenge owner with the first label `_acme-challenge`. A final dot is optional. The name limit is 255 DNS wire bytes and each label is 1–63 bytes. Labels may contain ASCII letters, digits, underscores and internal hyphens. For example, `_acme-challenge.dns-01.example.` is valid. A hyphen at the start or end of any label is invalid on every platform. Nameserver names also exclude underscores. Supply internationalized names as validated ASCII A-labels.

Use exactly 43 case-sensitive base64url characters for the expected value. Invalid caller arguments raise `ArgumentException` before DNS I/O. At every discovery step, including final confirmation, an exact-owner IN CNAME with an unsupported target terminates the wait with `InvalidDiscovery / UnsupportedName`. This also applies to a selected zone or nameserver outside the supported name profile, including IP literals. An applicable ancestor DNAME takes precedence and gives `UnsupportedAlias`. For supported CNAME targets, an alias in a nameserver address reply gives `UnsupportedAlias`. Distinct targets for the queried owner in one CNAME, SOA or NS reply give `ConflictingCname`. A single alias during SOA or NS lookup prompts a fresh discovery. The checker never queries a rejected target.

Discovery queries the configured endpoint for exact-owner IN CNAME records, then walks upward for an exact-owner SOA answer. It reads the zone's NS set and queries both A and AAAA for each member. Address hints from the Additional section are ignored. A missing family response, unavailable nameserver or temporary bootstrap failure can prevent readiness. The chosen bootstrap defines the view. DNSSEC authentication, parent-delegation verification, every anycast site and global cache convergence are outside the coverage.

## Reading the result

`Ready` requires a complete round. Direct TXT requests use port 53 with recursion disabled. IPv4 routes are tried first in numeric order, followed by IPv6. An unreachable route permits another address for that nameserver. The first correlated reply decides its observation, even when the reply lacks the expected value. A truncated UDP exchange allows one TCP fallback. TXT character-strings join only within a single resource record. Owner, class, authoritative flag, response code and exact data all matter.

Inspect `Outcome`, `Reason`, `Nameservers` and each member's `Endpoints`. Unused addresses carry `NotAttempted`. A started route reports its last transport, completion time and elapsed duration, including for a short frame, parse failure or timeout. A responding endpoint over the record limit carries `InvalidResponse` and its response code. `TargetOwner` and `Zone` identify the last complete discovery. Both are null until the first complete discovery, even when a partial chain or nameserver evidence is available.

A new CNAME at the end of the known path can appear in a CNAME, SOA or zone-apex NS answer. If discovery then times out, `CnameChain` shows the new path. Nameservers and endpoints from the old path are cleared, and both observation times are null until another direct round starts. A changed nameserver set can also supersede a round. A lookup that only repeats part of the known path preserves the previous observations and interval. `CompletedRounds` still includes earlier rounds. `InvalidDiscovery` covers structurally unusable names or aliases. `DestinationBlocked` identifies a prohibited route. `LimitExceeded` identifies exhausted work or topology limits. At completion, caller cancellation takes priority and throws `OperationCanceledException` with the caller's token. Otherwise reaching the overall deadline returns `TimedOut` with the available evidence.

| Per operation | Default or limit |
|---|---|
| Overall timeout | 2 min, configurable from 1 s to 30 min |
| Whole query including TCP fallback | 2 s, configurable from 100 ms to 10 s. Construction requires `QueryTimeout <= Timeout`. Set both for an overall timeout below 2 s. |
| Poll interval | 2 s, configurable from 250 ms to 30 s |
| Concurrent and total logical queries | 4 concurrent and 2,048 total, including confirmation |
| Topology | 8 CNAME links, 16 nameservers, 8 addresses per nameserver, 4 change restarts |
| Response | 512 resource records after parsing, one DNS frame up to 65,535 bytes |

For `DiscoveryUnavailable`, check that the configured bootstrap responds and returns the expected SOA and complete NS set. Check both A and AAAA lookups for each nameserver. An empty family can be valid when the other supplies addresses. A failed lookup leaves discovery incomplete. For `MissingValue`, check that the DNS provider has published the expected TXT at the final owner, then query the reported authoritative endpoint directly with recursion disabled. Keep the ACME challenge pending until your application has the evidence it needs.

## Destination and privacy controls

Bootstrap trust applies only to discovery. Discovery stops at the first address answer containing a prohibited address. Direct queries require the complete address set to pass a fixed public-unicast policy. A trusted host can allow up to 16 exact additional unicast addresses through `AllowedNonPublicAuthoritativeAddresses`. Allowing loopback, link-local or private addresses authorizes outbound DNS traffic to those addresses. Unspecified addresses, multicast, limited broadcast and scoped IPv6 are rejected. Apply host-level egress controls and admission limits when inputs come from other users. [Destination policy](https://github.com/KeelMatrix/DnsReadiness/blob/main/SECURITY.md)

After a complete Ready operation, shared KeelMatrix telemetry may store local identity and queue data and make a best-effort outbound request. DNS names, answers, challenge values and nameserver addresses are excluded. Set `KEELMATRIX_NO_TELEMETRY=1` to opt out. [Privacy](https://github.com/KeelMatrix/DnsReadiness/blob/main/PRIVACY.md)

## Compatibility and examples

The NuGet package contains `net8.0` and `netstandard2.0` assemblies. The GitHub Actions matrix tests each assembly on .NET 10 and .NET 11 on Windows Server 2025 (x64), Ubuntu 26.04 (x64) and native macOS 26 (arm64). On each host, the test suite exercises UDP queries, TCP fallback and cancellation. [Validation runs](https://github.com/KeelMatrix/DnsReadiness/actions/workflows/validate.yml)

The Observe sample consumes the package and prints the outcome, reason and per-server status. [Observe sample](https://github.com/KeelMatrix/DnsReadiness/tree/main/samples/Observe)

## Building from source

Use the .NET SDK in `global.json`, both .NET 10 and 11 runtimes, and PowerShell 7.4 or later. Run `pwsh build/validate.ps1` to restore, build, test and exercise the packages. See the [build guide](build/README.md) and [local DNS and ACME fixtures](tests/staging/README.md).
