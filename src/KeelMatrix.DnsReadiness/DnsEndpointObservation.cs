namespace KeelMatrix.DnsReadiness;

/// <summary>Latest evidence for one numeric route to a nameserver.</summary>
public sealed class DnsEndpointObservation
{
    internal DnsEndpointObservation(
        string address,
        DnsAuthorityStatus status,
        DnsTransport? transport,
        int? dnsResponseCode,
        DateTimeOffset? observedAtUtc,
        TimeSpan elapsed)
    {
        Address = address;
        Status = status;
        Transport = transport;
        DnsResponseCode = dnsResponseCode;
        ObservedAtUtc = observedAtUtc;
        Elapsed = elapsed;
    }

    /// <summary>Canonical numeric address.</summary>
    public string Address { get; }

    /// <summary>Authoritative DNS port.</summary>
    public int Port => 53;

    /// <summary>Observation on this route.</summary>
    public DnsAuthorityStatus Status { get; }

    /// <summary>Last transport started on this route. Null until a send starts.</summary>
    public DnsTransport? Transport { get; }

    /// <summary>Numeric response code of a correlated reply, when available.</summary>
    public int? DnsResponseCode { get; }

    /// <summary>UTC completion time for a started observation, including an interrupted exchange.</summary>
    public DateTimeOffset? ObservedAtUtc { get; }

    /// <summary>Monotonic duration of this attempt.</summary>
    public TimeSpan Elapsed { get; }
}
