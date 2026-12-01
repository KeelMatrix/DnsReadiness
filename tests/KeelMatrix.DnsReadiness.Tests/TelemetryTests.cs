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
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref heartbeats) == 32, TimeSpan.FromSeconds(3)));
        Assert.Equal((1, 32, 32), (created, activations, heartbeats));
    }

    [Fact]
    public async Task NotificationObservesAnAlreadyCompletedOperation()
    {
        var f = new Fixture();
        using var caller = new CancellationTokenSource();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var notified = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Before = (_, token) => release.Task.WaitAsync(token);
        Task<DnsReadinessResult>? operation = null;
        var checker = f.Checker(signal: () =>
        {
            notified.SetResult(operation!.IsCompletedSuccessfully);
            caller.Cancel();
            f.Advance(TimeSpan.FromSeconds(2));
        });
        operation = checker.WaitAsync(Fixture.Owner, Fixture.Value, caller.Token);
        release.SetResult();
        Assert.True(await notified.Task.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal(DnsReadinessOutcome.Ready, (await operation).Outcome);
        Assert.Equal(TimeSpan.Zero, (await operation).Elapsed);
    }

    [Fact]
    public async Task FailureInActivationDoesNotChangeEvidenceOrSkipHeartbeat()
    {
        int heartbeats = 0;
        var adapter = new ReadyTelemetry(() => (() => throw new IOException(), () => heartbeats++));
        var f = new Fixture();
        var evidence = await f.Checker(signal: adapter.Track).WaitAsync(Fixture.Owner, Fixture.Value);
        Assert.Equal(DnsReadinessOutcome.Ready, evidence.Outcome);
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref heartbeats) == 1, TimeSpan.FromSeconds(3)));
    }
}
