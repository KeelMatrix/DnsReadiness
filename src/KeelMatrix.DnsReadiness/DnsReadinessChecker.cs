using KeelMatrix.Telemetry;

namespace KeelMatrix.DnsReadiness;

/// <summary>Waits for authoritative DNS-01 TXT observations through one explicitly trusted discovery resolver.</summary>
public sealed class DnsReadinessChecker
{
    private static readonly Lazy<Client> Telemetry = new(() => new Client("dnsreadiness", typeof(DnsReadinessChecker)));
    private readonly Settings settings;
    private readonly IDnsWire wire;
    private readonly IClock clock;
    private readonly Action eligible;

    /// <summary>Validates and snapshots options without performing DNS I/O.</summary>
    public DnsReadinessChecker(DnsReadinessOptions options) : this(options, new DnsWire(), new Clock(), TrackReady) { }

    internal DnsReadinessChecker(DnsReadinessOptions options, IDnsWire wire, IClock clock, Action eligible)
    {
        settings = new Settings(options);
        this.wire = wire;
        this.clock = clock;
        this.eligible = eligible;
    }

    /// <summary>Waits for exact per-nameserver observations and an unchanged final discovery.</summary>
    /// <param name="challengeOwner">ASCII challenge name beginning with the _acme-challenge label.</param>
    /// <param name="expectedValue">Exact 43-character base64url DNS-01 digest representation.</param>
    /// <param name="cancellationToken">Caller cancellation takes priority and throws with this token.</param>
    /// <returns>Bounded evidence for the latest discovery or observation round.</returns>
    public Task<DnsReadinessResult> WaitAsync(string challengeOwner, string expectedValue, CancellationToken cancellationToken = default)
    {
        string owner = DnsNames.Owner(challengeOwner);
        DnsNames.ValidateValue(expectedValue);
        cancellationToken.ThrowIfCancellationRequested();
        return new Operation(settings, wire, clock, owner, expectedValue, cancellationToken).RunAsync(eligible);
    }

    private static void TrackReady()
    {
        var client = Telemetry.Value;
        client.TrackActivation();
        client.TrackHeartbeat();
    }
}
