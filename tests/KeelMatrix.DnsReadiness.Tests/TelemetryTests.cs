using Xunit;

namespace KeelMatrix.DnsReadiness.Tests;

public class TelemetryTests
{
    [Fact]
    public async Task LazyAdapterCallsBothSignalsForEveryEligibleOperation()
    {
        int created = 0, activations = 0, heartbeats = 0;
        var adapter = new ReadyTelemetry(() =>
        {
            Interlocked.Increment(ref created);
            return (() => Interlocked.Increment(ref activations), () => Interlocked.Increment(ref heartbeats));
        });
        var f = new Fixture();
        var checker = f.Checker(signal: adapter.Track);
        Assert.Equal(0, created);
        await Task.WhenAll(Enumerable.Range(0, 32).Select(_ => Task.Run(() => checker.WaitAsync(Fixture.Owner, Fixture.Value))));
        Assert.Equal((1, 32, 32), (created, activations, heartbeats));
    }

    [Fact]
    public async Task FailureInActivationDoesNotChangeEvidenceOrSkipHeartbeat()
    {
        int heartbeats = 0;
        var adapter = new ReadyTelemetry(() => (() => throw new IOException(), () => heartbeats++));
        var f = new Fixture();
        var evidence = await f.Checker(signal: adapter.Track).WaitAsync(Fixture.Owner, Fixture.Value);
        Assert.Equal(DnsReadinessOutcome.Ready, evidence.Outcome);
        Assert.Equal(1, heartbeats);
    }
}
