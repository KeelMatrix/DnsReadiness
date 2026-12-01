namespace KeelMatrix.DnsReadiness;

/// <summary>Immutable evidence from a bounded DNS-01 readiness operation.</summary>
public sealed class DnsReadinessResult
{
    internal DnsReadinessResult(
        DnsReadinessOutcome outcome,
        DnsReadinessReason reason,
        string originalOwner,
        string? targetOwner,
        string? zone,
        IReadOnlyList<string> cnameChain,
        IReadOnlyList<DnsAuthorityObservation> nameservers,
        DateTimeOffset startedAtUtc,
        DateTimeOffset completedAtUtc,
        DateTimeOffset? observationStartedAtUtc,
        DateTimeOffset? observationCompletedAtUtc,
        TimeSpan elapsed,
        int completedRounds,
        int logicalQueries,
        int topologyRestarts)
    {
        Outcome = outcome;
        Reason = reason;
        OriginalOwner = originalOwner;
        TargetOwner = targetOwner;
        Zone = zone;
        CnameChain = cnameChain;
        Nameservers = nameservers;
        StartedAtUtc = startedAtUtc;
        CompletedAtUtc = completedAtUtc;
        ObservationStartedAtUtc = observationStartedAtUtc;
        ObservationCompletedAtUtc = observationCompletedAtUtc;
        Elapsed = elapsed;
        CompletedRounds = completedRounds;
        LogicalQueries = logicalQueries;
        TopologyRestarts = topologyRestarts;
    }

    /// <summary>Terminal operation outcome.</summary>
    public DnsReadinessOutcome Outcome { get; }

    /// <summary>Explanation of the terminal outcome.</summary>
    public DnsReadinessReason Reason { get; }

    /// <summary>Scope of the observations.</summary>
    public DnsReadinessCoverage Coverage => DnsReadinessCoverage.EveryDiscoveredNameserver;

    /// <summary>Normalized caller-supplied challenge owner.</summary>
    public string OriginalOwner { get; }

    /// <summary>Final owner of the last complete discovery. Null until a complete view is available.</summary>
    public string? TargetOwner { get; }

    /// <summary>Zone of the last complete discovery. Null until a complete view is available.</summary>
    public string? Zone { get; }

    /// <summary>Latest discovered CNAME path, beginning with the original owner. A CNAME, SOA or zone-apex NS answer can extend the path before discovery completes.</summary>
    public IReadOnlyList<string> CnameChain { get; }

    /// <summary>Latest bounded nameserver evidence. Empty when discovery has learned a changed alias but has yet to discover nameservers for that path.</summary>
    public IReadOnlyList<DnsAuthorityObservation> Nameservers { get; }

    /// <summary>UTC time the wait began.</summary>
    public DateTimeOffset StartedAtUtc { get; }

    /// <summary>UTC time the wait finished.</summary>
    public DateTimeOffset CompletedAtUtc { get; }

    /// <summary>Start of the reported direct observation round. Null for discovery-only evidence.</summary>
    public DateTimeOffset? ObservationStartedAtUtc { get; }

    /// <summary>End of the reported direct observation round. Null for an interrupted round or discovery-only evidence.</summary>
    public DateTimeOffset? ObservationCompletedAtUtc { get; }

    /// <summary>Total monotonic duration.</summary>
    public TimeSpan Elapsed { get; }

    /// <summary>Total completed direct observation rounds, including rounds for superseded views.</summary>
    public int CompletedRounds { get; }

    /// <summary>Number of admitted DNS queries including final discovery.</summary>
    public int LogicalQueries { get; }

    /// <summary>Number of restarts caused by a complete confirmation that changed the discovery view.</summary>
    public int TopologyRestarts { get; }
}
