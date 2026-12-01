using System.Net;

namespace KeelMatrix.DnsReadiness;

/// <summary>Configures a checker. The checker snapshots the configuration at construction.</summary>
public sealed class DnsReadinessOptions
{
    private readonly IPEndPoint bootstrap;

    /// <summary>Selects the trusted recursive resolver used for every discovery query.</summary>
    public DnsReadinessOptions(IPEndPoint bootstrapResolver)
    {
        if (bootstrapResolver is null) throw new ArgumentNullException(nameof(bootstrapResolver));
        var address = Destinations.Copy(bootstrapResolver.Address);
        if (bootstrapResolver.Port == 0 || !Destinations.CanBeEndpoint(address))
            throw new ArgumentException("Specify a unicast address and a nonzero port.", nameof(bootstrapResolver));
        bootstrap = new IPEndPoint(address, bootstrapResolver.Port);
    }

    /// <summary>A defensive copy of the configured discovery endpoint.</summary>
    public IPEndPoint BootstrapResolver => new(Destinations.Copy(bootstrap.Address), bootstrap.Port);

    /// <summary>Overall deadline, from one second to thirty minutes. Defaults to two minutes.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>Maximum duration of one logical query including TCP fallback. Defaults to two seconds. Set between 100 milliseconds and ten seconds, at most Timeout.</summary>
    public TimeSpan QueryTimeout { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Delay after an unsuccessful round. Defaults to two seconds. Set between 250 milliseconds and thirty seconds.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Up to sixteen exact additional unicast addresses trusted for direct port 53 queries.</summary>
    public IReadOnlyList<IPAddress> AllowedNonPublicAuthoritativeAddresses { get; set; } = Array.Empty<IPAddress>();
}

internal sealed class Settings
{
    internal Settings(DnsReadinessOptions options)
    {
        if (options is null) throw new ArgumentNullException(nameof(options));
        Bootstrap = options.BootstrapResolver;
        Timeout = Range(options.Timeout, 1000, 1800000, nameof(options.Timeout));
        QueryTimeout = Range(options.QueryTimeout, 100, 10000, nameof(options.QueryTimeout));
        if (QueryTimeout > Timeout)
            throw new ArgumentOutOfRangeException(nameof(options.QueryTimeout), "QueryTimeout must be less than or equal to Timeout.");
        PollInterval = Range(options.PollInterval, 250, 30000, nameof(options.PollInterval));
        var addresses = options.AllowedNonPublicAuthoritativeAddresses;
        if (addresses == null || addresses.Count > 16)
            throw new ArgumentException("Supply up to sixteen exact address exceptions.", nameof(options));
        for (int i = 0; i < addresses.Count; i++)
        {
            var address = Destinations.Copy(addresses[i]);
            if (!Destinations.CanBeEndpoint(address)) throw new ArgumentException("Invalid address exception.", nameof(options));
            exceptions.Add(address);
        }
    }

    private readonly HashSet<IPAddress> exceptions = new();
    internal IPEndPoint Bootstrap { get; }
    internal TimeSpan Timeout { get; }
    internal TimeSpan QueryTimeout { get; }
    internal TimeSpan PollInterval { get; }
    internal bool Allows(IPAddress address) =>
        Destinations.CanBeEndpoint(address) && (Destinations.Public(address) || exceptions.Contains(address));

    private static TimeSpan Range(TimeSpan value, double min, double max, string name) =>
        value.TotalMilliseconds >= min && value.TotalMilliseconds <= max ? value : throw new ArgumentOutOfRangeException(name);
}
