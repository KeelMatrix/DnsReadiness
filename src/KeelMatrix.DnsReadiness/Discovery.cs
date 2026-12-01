using System.Net;
using DnsClientX;

namespace KeelMatrix.DnsReadiness;

internal sealed partial class Operation
{
    private async Task<bool> Discover(View view)
    {
        try
        {
            string name = owner;
            while (true)
            {
                var reply = await Bootstrap(name, DnsRecordType.CNAME).ConfigureAwait(false);
                if (reply == null) return false;
                string? target = null;
                foreach (var record in reply.Answers.Where(a => a.Is(name, DnsRecordType.CNAME)))
                {
                    var next = SupportedName(record.Value);
                    if (target != null && next != target) throw Invalid(DnsReadinessReason.ConflictingCname);
                    target = next;
                }
                if (target == null) break;
                if (view.Chain.Contains(target)) throw Invalid(DnsReadinessReason.CnameCycle);
                if (view.Chain.Count == 9) throw Limit(DnsReadinessReason.CnameLimit);
                view.Chain.Add(target);
                name = target;
            }

            view.Target = name;
            string zone = name;
            while (true)
            {
                var reply = await Bootstrap(zone, DnsRecordType.SOA).ConfigureAwait(false);
                if (reply == null) return false;
                if (reply.Answers.Any(a => a.Is(zone, DnsRecordType.CNAME))) return false;
                if (reply.Code == 0 && reply.Answers.Any(a => a.Is(zone, DnsRecordType.SOA))) break;
                if (zone == ".") return false;
                zone = zone.Substring(zone.IndexOf('.') + 1);
                if (zone.Length == 0) zone = ".";
            }
            view.Zone = zone == "." ? zone : SupportedName(zone);
            var ns = await Bootstrap(zone, DnsRecordType.NS).ConfigureAwait(false);
            if (ns == null || ns.Code != 0 || ns.Answers.Any(a => a.Is(zone, DnsRecordType.CNAME))) return false;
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
                    var reply = await Bootstrap(server.Name, type).ConfigureAwait(false);
                    if (reply == null) { resolved = false; continue; }
                    if (reply.Answers.Any(a => a.Is(server.Name, DnsRecordType.CNAME))) throw Invalid(DnsReadinessReason.UnsupportedAlias);
                    if (reply.Code != 0) { resolved = false; continue; }
                    foreach (var record in reply.Answers.Where(a => a.Is(server.Name, type)))
                    {
                        if (record.Bytes?.Length != (type == DnsRecordType.A ? 4 : 16)) { resolved = false; continue; }
                        addresses.Add(Destinations.Copy(new IPAddress(record.Bytes)));
                        if (addresses.Count > 8) throw Limit(DnsReadinessReason.AddressLimit);
                    }
                }
                if (resolved && addresses.Count > 0) server.SetAddresses(addresses);
                else
                {
                    complete = false;
                    var blocked = new HashSet<IPAddress>(addresses.Where(ip => !settings.Allows(ip)));
                    if (blocked.Count > 0) server.SetAddresses(blocked);
                }
            }
            if (view.Servers.SelectMany(s => s.Addresses).Any(ip => !settings.Allows(ip)))
                throw Halt(DnsReadinessOutcome.DestinationBlocked, DnsReadinessReason.DestinationPolicy);
            return complete;
        }
        catch (Stop)
        {
            SetView(view);
            throw;
        }
    }

    private static readonly DnsRecordType[] AddressTypes = { DnsRecordType.A, DnsRecordType.AAAA };

    private async Task<Reply?> Bootstrap(string name, DnsRecordType type)
    {
        var exchange = await Query(settings.Bootstrap, name, type, true).ConfigureAwait(false);
        var reply = exchange.Reply;
        if (exchange.Status != DnsAuthorityStatus.NotAttempted || reply == null || reply.Code is not (0 or 3)) return null;
        RejectDname(reply, name);
        if (type != DnsRecordType.CNAME)
            foreach (var alias in reply.Answers.Where(a => a.Is(name, DnsRecordType.CNAME)))
                SupportedName(alias.Value);
        return reply;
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
