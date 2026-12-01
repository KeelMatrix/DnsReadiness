namespace KeelMatrix.DnsReadiness;

/// <summary>Waits for authoritative DNS-01 TXT observations through one explicitly trusted discovery resolver.</summary>
public sealed class DnsReadinessChecker
{
    private readonly Settings settings;
    private readonly IDnsWire wire;
    private readonly IClock clock;
    private readonly Action eligible;

    /// <summary>Validates and snapshots options without performing DNS I/O.</summary>
    public DnsReadinessChecker(DnsReadinessOptions options) : this(options, new DnsWire(), new Clock(), ReadyTelemetry.Shared.Track) { }

    internal DnsReadinessChecker(DnsReadinessOptions options, IDnsWire wire, IClock clock, Action eligible)
    {
        settings = new Settings(options);
        this.wire = wire;
        this.clock = clock;
        this.eligible = eligible;
    }

    /// <summary>Waits for exact per-nameserver observations and an unchanged final discovery.</summary>
    /// <param name="challengeOwner">ASCII challenge name beginning with the _acme-challenge label. Hyphens are allowed only inside labels.</param>
    /// <param name="expectedValue">Exact 43-character base64url DNS-01 digest representation.</param>
    /// <param name="cancellationToken">Cancellation observed at publication takes priority and throws with this token.</param>
    /// <returns>Bounded evidence for the latest discovery or observation round.
    /// An unsupported exact-owner CNAME target or selected nameserver or zone yields UnsupportedName.
    /// Applicable DNAMEs take precedence. They and supported-name aliases of nameservers yield UnsupportedAlias.
    /// Otherwise distinct supported CNAME targets in one discovery reply yield ConflictingCname.
    /// At the overall deadline the result is TimedOut with the available evidence.</returns>
    /// <exception cref="ArgumentException">The owner or expected value is invalid. Validation occurs before DNS I/O.</exception>
    public Task<DnsReadinessResult> WaitAsync(string challengeOwner, string expectedValue, CancellationToken cancellationToken = default)
    {
        string owner = DnsNames.Owner(challengeOwner);
        DnsNames.ValidateValue(expectedValue);
        cancellationToken.ThrowIfCancellationRequested();
        var operation = new Operation(settings, wire, clock, owner, expectedValue, cancellationToken).RunAsync();
        _ = operation.ContinueWith(completed =>
        {
            if (completed.Result.Outcome == DnsReadinessOutcome.Ready)
            {
                try { eligible(); } catch (Exception) { /* Delivery is best effort. */ }
            }
        }, CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
        return operation;
    }

}
