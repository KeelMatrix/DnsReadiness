using System.Net;

namespace KeelMatrix.DnsReadiness;

internal sealed class View
{
    internal View(string owner) => Chain.Add(owner);
    internal List<string> Chain { get; } = new();
    internal string? Target { get; set; }
    internal string? Zone { get; set; }
    internal Server[] Servers { get; set; } = Array.Empty<Server>();

    internal bool SameAs(View other) =>
        Zone == other.Zone && Chain.SequenceEqual(other.Chain) && Servers.Length == other.Servers.Length &&
        Servers.Zip(other.Servers, (left, right) => left.Name == right.Name && left.Addresses.SequenceEqual(right.Addresses)).All(equal => equal);
}

internal sealed class Server
{
    internal Server(string name) => Name = name;
    internal string Name { get; }
    internal DnsAuthorityStatus Status { get; set; } = DnsAuthorityStatus.AddressResolutionFailed;
    internal IPAddress[] Addresses { get; private set; } = Array.Empty<IPAddress>();
    internal DnsEndpointObservation[] Endpoints { get; private set; } = Array.Empty<DnsEndpointObservation>();

    internal void SetAddresses(HashSet<IPAddress> addresses)
    {
        Addresses = addresses.ToArray();
        Array.Sort(Addresses, Destinations.Compare);
        Endpoints = Addresses.Select(ip => new DnsEndpointObservation(ip.ToString(), DnsAuthorityStatus.NotAttempted,
            null, null, null, TimeSpan.Zero)).ToArray();
        Status = DnsAuthorityStatus.NotAttempted;
    }

    internal DnsAuthorityObservation Snapshot() => new(Name, Status, Endpoints);
}
