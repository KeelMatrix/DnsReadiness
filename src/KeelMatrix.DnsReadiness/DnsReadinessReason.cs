namespace KeelMatrix.DnsReadiness;

/// <summary>The reason the operation ended.</summary>
public enum DnsReadinessReason
{
    /// <summary>The operation succeeded.</summary>
    None,
    /// <summary>The operation reached its deadline.</summary>
    Deadline,
    /// <summary>Complete discovery was unavailable at the deadline.</summary>
    DiscoveryUnavailable,
    /// <summary>A canonical-name target repeated.</summary>
    CnameCycle,
    /// <summary>One CNAME, SOA or NS reply contained multiple distinct supported CNAME targets for the queried owner.</summary>
    ConflictingCname,
    /// <summary>The discovery view requires an unsupported alias.</summary>
    UnsupportedAlias,
    /// <summary>A discovered name is outside the supported presentation syntax.</summary>
    UnsupportedName,
    /// <summary>A derived destination is prohibited.</summary>
    DestinationPolicy,
    /// <summary>The chain exceeds eight links.</summary>
    CnameLimit,
    /// <summary>The zone has more than sixteen nameservers.</summary>
    NameserverLimit,
    /// <summary>A nameserver has more than eight addresses.</summary>
    AddressLimit,
    /// <summary>A response has more than 512 resource records.</summary>
    RecordLimit,
    /// <summary>The operation exhausted its logical-query budget.</summary>
    QueryLimit,
    /// <summary>Final discovery changed a fifth time.</summary>
    TopologyChangeLimit,
}
