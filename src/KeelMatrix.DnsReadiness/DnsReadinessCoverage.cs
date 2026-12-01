namespace KeelMatrix.DnsReadiness;

/// <summary>The scope of authoritative observations.</summary>
public enum DnsReadinessCoverage
{
    /// <summary>One qualifying route to each nameserver in the confirmed bootstrap view.</summary>
    EveryDiscoveredNameserver,
}
