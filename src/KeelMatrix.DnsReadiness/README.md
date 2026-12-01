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

## Inputs and results

Supply an ASCII `_acme-challenge` owner and its exact 43-character base64url value. Hyphens are legal inside a label. A leading or trailing hyphen raises `ArgumentException` for a supplied owner. An invalid target of a relevant CNAME or NS record gives `InvalidDiscovery / UnsupportedName` before the checker sends to that target. An applicable DNAME takes precedence and gives `UnsupportedAlias`. Supported CNAME targets in a nameserver address reply give the same reason. In a CNAME, SOA or NS reply, distinct supported targets for the queried owner give `ConflictingCname`. At completion, caller cancellation throws with the caller's token. Otherwise expiry returns `TimedOut` with the available evidence.

The default overall timeout is two minutes (1 second–30 minutes). The default whole-query timeout is two seconds (100 milliseconds–10 seconds). Construction requires `QueryTimeout <= Timeout`. The poll interval defaults to two seconds (250 milliseconds–30 seconds).

Inspect `Outcome`, `Reason` and the per-nameserver endpoints. `TargetOwner` and `Zone` identify the last complete discovery and are null until discovery succeeds. A CNAME, SOA or zone-apex NS answer can reveal a new alias at the end of the known path. If rediscovery stops there, `CnameChain` includes the new link, `Nameservers` is empty and both observation times are null. Completed rounds still count. A changed nameserver set can also supersede an earlier round. Attempted routes include their last transport and completion time, even on an interrupted round. For `DiscoveryUnavailable`, check the trusted resolver's SOA, NS and both address-family responses. For `MissingValue`, verify TXT publication at the final owner on the responding authority. [Discovery, route evidence and limits](https://github.com/KeelMatrix/DnsReadiness#inputs-and-discovery)

Direct TXT queries use port 53. A prohibited address stops discovery before the next lookup. The result retains the known routes with the denied endpoint marked `NotAttempted`. Only trusted configuration should grant an exact nonpublic destination exception. The package includes SECURITY.md and PRIVACY.md. [Destination policy](https://github.com/KeelMatrix/DnsReadiness/blob/main/SECURITY.md)

After Ready, optional telemetry may store local identity and queue events for outbound delivery. It receives no DNS names, addresses or TXT values. Delivery failures leave the DNS result intact. Set `KEELMATRIX_NO_TELEMETRY=1` before starting your app to opt out. [Privacy and the shared client](https://github.com/KeelMatrix/DnsReadiness/blob/main/PRIVACY.md)

The library ships `net8.0` and `netstandard2.0` assets. See the repository for host qualification and the package-backed Observe sample. [Compatibility and examples](https://github.com/KeelMatrix/DnsReadiness#compatibility-and-examples)
