namespace KeelMatrix.DnsReadiness;

/// <summary>The protocol used for a DNS exchange.</summary>
public enum DnsTransport
{
    /// <summary>DNS over UDP.</summary>
    Udp,
    /// <summary>DNS over TCP after a truncated UDP reply.</summary>
    Tcp,
}
