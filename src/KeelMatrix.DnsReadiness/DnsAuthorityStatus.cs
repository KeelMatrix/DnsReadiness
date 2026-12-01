namespace KeelMatrix.DnsReadiness;

/// <summary>The latest evidence for a nameserver or route.</summary>
public enum DnsAuthorityStatus
{
    /// <summary>No query was made on this route.</summary>
    NotAttempted,
    /// <summary>An authoritative answer contained the expected TXT bytes.</summary>
    Matched,
    /// <summary>The answer lacked the expected value.</summary>
    MissingValue,
    /// <summary>The server reported that the name does not exist.</summary>
    NameError,
    /// <summary>The server refused the query.</summary>
    Refused,
    /// <summary>The server reported a failure.</summary>
    ServerFailure,
    /// <summary>The authoritative-answer flag was clear.</summary>
    NotAuthoritative,
    /// <summary>The reply was malformed, uncorrelated, truncated or otherwise unusable.</summary>
    InvalidResponse,
    /// <summary>No DNS reply was available within the query budget.</summary>
    Unreachable,
    /// <summary>The bootstrap did not supply complete address evidence.</summary>
    AddressResolutionFailed,
}
