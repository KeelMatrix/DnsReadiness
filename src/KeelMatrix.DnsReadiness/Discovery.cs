using System.Net;
using DnsClientX;

namespace KeelMatrix.DnsReadiness;

internal sealed partial class Operation
{
    private async Task<bool> Discover(View view)
    {
        discoveryUnavailable = true;
        try
        {
            bool complete = await PopulateView(view).ConfigureAwait(false);
            discoveryUnavailable = !complete;
            return complete;
        }
        finally
        {
            if (discoveryUnavailable && (view.Servers.Length != 0 || ChainChanged(view) ||
                (view.Zone != null && view.Zone != latest.Zone)))
                SetView(view);
        }
    }

    private bool ChainChanged(View view)
    {
        // A matching prefix alone cannot supersede a previously learned path.
        return !view.Chain.SequenceEqual(latest.Chain.Take(view.Chain.Count)) ||
            (view.Target != null && view.Chain.Count != latest.Chain.Count);
    }

    private async Task<bool> PopulateView(View view)
    {
        string name = owner;
        while (true)
        {
            var (reply, target) = await Bootstrap(view, name, DnsRecordType.CNAME).ConfigureAwait(false);
            if (reply == null) return false;
            if (target == null) break;
            name = target;
        }

        view.Target = name;
        string zone = name;
        while (true)
        {
            var (reply, _) = await Bootstrap(view, zone, DnsRecordType.SOA).ConfigureAwait(false);
            if (reply == null) return false;
            if (reply.Code == 0 && reply.Answers.Any(a => a.Is(zone, DnsRecordType.SOA))) break;
            if (zone == ".") return false;
            zone = zone.Substring(zone.IndexOf('.') + 1);
            if (zone.Length == 0) zone = ".";
        }
        view.Zone = zone == "." ? zone : SupportedName(zone);
        var (ns, _) = await Bootstrap(view, zone, DnsRecordType.NS).ConfigureAwait(false);
        if (ns == null || ns.Code != 0) return false;
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var record in ns.Answers.Where(a => a.Is(zone, DnsRecordType.NS)))
        {
            names.Add(SupportedName(record.Value, true));
            if (names.Count > 16) throw Limit(DnsReadinessReason.NameserverLimit);
        }
        if (names.Count == 0) return false;
        view.Servers = names.Select(n => new Server(n)).ToArray();
        bool complete = true;
        foreach (var server in view.Servers)
        {
            var addresses = new HashSet<IPAddress>();
            bool resolved = true;
            foreach (var type in AddressTypes)
            {
                var (reply, _) = await Bootstrap(view, server.Name, type).ConfigureAwait(false);
                if (reply?.Code != 0) { resolved = false; continue; }
                foreach (var record in reply.Answers.Where(a => a.Is(server.Name, type)))
                {
                    if (record.Bytes?.Length != (type == DnsRecordType.A ? 4 : 16)) { resolved = false; continue; }
                    addresses.Add(Destinations.Copy(new IPAddress(record.Bytes)));
                    if (addresses.Count > 8) throw Limit(DnsReadinessReason.AddressLimit);
                }
                if (addresses.Any(ip => !settings.Allows(ip)))
                {
                    server.SetAddresses(addresses);
                    throw Halt(DnsReadinessOutcome.DestinationBlocked, DnsReadinessReason.DestinationPolicy);
                }
            }
            if (resolved && addresses.Count > 0) server.SetAddresses(addresses);
            else complete = false;
        }
        return complete;
    }

    private static readonly DnsRecordType[] AddressTypes = { DnsRecordType.A, DnsRecordType.AAAA };

    private async Task<(Reply? Response, string? Alias)> Bootstrap(View view, string name, DnsRecordType type)
    {
        var exchange = await Query(settings.Bootstrap, name, type, true).ConfigureAwait(false);
        CheckTime();
        var reply = exchange.Reply;
        if (exchange.Status != DnsAuthorityStatus.NotAttempted || reply == null || reply.Code is not (0 or 3)) return default;
        RejectDname(reply, name);
        string? target = null;
        bool conflict = false;
        foreach (var record in reply.Answers.Where(a => a.Is(name, DnsRecordType.CNAME)))
        {
            var next = SupportedName(record.Value);
            conflict |= target != null && target != next;
            target = next;
        }
        if (target == null) return (reply, null);
        if (type is DnsRecordType.A or DnsRecordType.AAAA)
            throw Invalid(DnsReadinessReason.UnsupportedAlias);
        if (conflict) throw Invalid(DnsReadinessReason.ConflictingCname);
        if (name != view.Chain[view.Chain.Count - 1]) return default;

        // An alias at the tail supersedes any provisional end-of-chain or zone.
        view.Target = null;
        view.Zone = null;
        if (view.Chain.Contains(target))
        {
            if (type == DnsRecordType.CNAME) throw Invalid(DnsReadinessReason.CnameCycle);
            return default;
        }
        if (view.Chain.Count == 9)
        {
            if (type == DnsRecordType.CNAME) throw Limit(DnsReadinessReason.CnameLimit);
            return default;
        }
        view.Chain.Add(target);
        // The CNAME walk follows immediately. A zone or membership lookup retries from the owner.
        return type == DnsRecordType.CNAME ? (reply, target) : default;
    }

    private string SupportedName(string value, bool nameserver = false) =>
        DnsNames.Normalize(value, nameserver) ?? throw Invalid(DnsReadinessReason.UnsupportedName);

    private void RejectDname(Reply reply, string name)
    {
        if (reply.Answers.Any(a => a.Class == 1 && a.Type == DnsRecordType.DNAME &&
            ((a.Owner == "." && name != ".") || name.EndsWith("." + a.Owner, StringComparison.OrdinalIgnoreCase))))
            throw Invalid(DnsReadinessReason.UnsupportedAlias);
    }

    private Stop Invalid(DnsReadinessReason reason) => Halt(DnsReadinessOutcome.InvalidDiscovery, reason);
    private Stop Limit(DnsReadinessReason reason) => Halt(DnsReadinessOutcome.LimitExceeded, reason);
}
