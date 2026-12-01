# KeelMatrix.DnsReadiness

Check whether expected DNS-01 TXT values are visible at every discovered authoritative nameserver, with bounded waiting and per-server evidence.

## Install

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

Use exactly 43 case-sensitive base64url characters for the expected value. Invalid caller arguments raise `ArgumentException` before DNS I/O. If an exact-owner IN CNAME or NS answer supplies a target with an invalid label, the checker returns `InvalidDiscovery` with reason `UnsupportedName` before querying that target.

Discovery queries the configured endpoint for exact-owner IN CNAME records, then walks upward for an exact-owner SOA answer. It reads the zone's NS set and queries both A and AAAA for each member. Address hints from the Additional section are ignored. A missing family response, unavailable nameserver or temporary bootstrap failure can prevent readiness. The chosen bootstrap defines the view. DNSSEC authentication, parent-delegation verification, every anycast site and global cache convergence are outside the coverage.

## Reading the result

`Ready` requires a complete round. Direct TXT requests use port 53 with recursion disabled. IPv4 routes are tried first in numeric order, followed by IPv6. An unreachable route permits another address for that nameserver. The first correlated reply decides its observation, even when the reply lacks the expected value. A truncated UDP exchange allows one TCP fallback. TXT character-strings join only within a single resource record. Owner, class, authoritative flag, response code and exact data all matter.

Inspect `Outcome`, `Reason`, `Nameservers` and each member's `Endpoints`. Unused addresses carry `NotAttempted`. Results include the latest evidence, observation interval and counters. `TimedOut` includes the last available evidence. `InvalidDiscovery` covers structurally unusable names or aliases. `DestinationBlocked` identifies a prohibited route. `LimitExceeded` identifies exhausted work or topology limits. Caller cancellation throws `OperationCanceledException` with the caller's token.

| Per operation | Default or limit |
|---|---|
| Overall timeout | 2 min, configurable from 1 s to 30 min |
| Whole query including TCP fallback | 2 s, configurable from 100 ms to 10 s and bounded by the overall timeout |
| Poll interval | 2 s, configurable from 250 ms to 30 s |
| Concurrent and total logical queries | 4 concurrent and 2,048 total, including confirmation |
| Topology | 8 CNAME links, 16 nameservers, 8 addresses per nameserver, 4 change restarts |
| Response | 512 resource records after parsing, one DNS frame up to 65,535 bytes |

## Destination and privacy controls

Bootstrap trust applies only to discovery. Direct queries require the complete address set to pass a fixed public-unicast policy. A trusted host can allow up to 16 exact additional unicast addresses through `AllowedNonPublicAuthoritativeAddresses`. Allowing loopback, link-local or private addresses authorizes outbound DNS traffic to those addresses. Unspecified addresses, multicast, limited broadcast and scoped IPv6 are rejected. Apply host-level egress controls and admission limits when inputs come from other users. [Destination policy](https://github.com/KeelMatrix/DnsReadiness/blob/main/SECURITY.md)

After a complete Ready operation, shared KeelMatrix telemetry may store local identity and queue data and make a best-effort outbound request. DNS names, answers, challenge values and nameserver addresses are excluded. Set `KEELMATRIX_NO_TELEMETRY=1` to opt out. [Privacy](https://github.com/KeelMatrix/DnsReadiness/blob/main/PRIVACY.md)

## Compatibility and examples

The NuGet package contains `net8.0` and `netstandard2.0` library assets. The qualification suite targets .NET 10 and 11 hosts. The command-line sample takes a bootstrap address, port, owner and expected value and prints per-server status. [Observe sample](https://github.com/KeelMatrix/DnsReadiness/tree/main/samples/Observe)

## Building from source

Use the .NET SDK in `global.json`, both .NET 10 and 11 runtimes, and PowerShell 7.4 or later. Run `pwsh build/validate.ps1` to restore, build, test and exercise the packages. `-WithoutIcon` creates development artifacts for local qualification when artwork is absent.
