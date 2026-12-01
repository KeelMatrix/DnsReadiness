namespace KeelMatrix.DnsReadiness;

/// <summary>Observations for a logical authoritative nameserver.</summary>
public sealed class DnsAuthorityObservation
{
    internal DnsAuthorityObservation(
        string name,
        DnsAuthorityStatus status,
        IReadOnlyList<DnsEndpointObservation> endpoints)
    {
        Name = name;
        Status = status;
        Endpoints = Array.AsReadOnly(endpoints.ToArray());
    }

    /// <summary>Normalized nameserver name.</summary>
    public string Name { get; }

    /// <summary>Result of the first responding route or the latest failure.</summary>
    public DnsAuthorityStatus Status { get; }

    /// <summary>All discovered routes in numerical address order.</summary>
    public IReadOnlyList<DnsEndpointObservation> Endpoints { get; }
}
