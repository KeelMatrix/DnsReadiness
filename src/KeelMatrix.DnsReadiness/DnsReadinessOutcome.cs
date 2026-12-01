namespace KeelMatrix.DnsReadiness;

/// <summary>The terminal outcome of a wait.</summary>
public enum DnsReadinessOutcome
{
    /// <summary>Every discovered nameserver matched and final discovery confirmed the view.</summary>
    Ready,
    /// <summary>The overall deadline expired.</summary>
    TimedOut,
    /// <summary>Discovery encountered an unsupported or inconsistent name or alias.</summary>
    InvalidDiscovery,
    /// <summary>A discovered address is prohibited.</summary>
    DestinationBlocked,
    /// <summary>A fixed operation limit was reached.</summary>
    LimitExceeded,
}
