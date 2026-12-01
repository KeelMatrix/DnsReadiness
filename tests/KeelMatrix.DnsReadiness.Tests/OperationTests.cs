using DnsClientX;
using Xunit;

namespace KeelMatrix.DnsReadiness.Tests;

public class OperationTests
{
    [Theory]
    [InlineData("discovery")]
    [InlineData("authority")]
    [InlineData("final")]
    public async Task LateSuccessNeverEscapesDeadline(string stage)
    {
        var f = new Fixture();
        int discoveries = 0;
        f.Respond = q =>
        {
            if (q.Type == DnsRecordType.CNAME) discoveries++;
            if (stage == "discovery" && discoveries == 1 ||
                stage == "authority" && !q.Recursive || stage == "final" && discoveries == 2)
                f.Advance(TimeSpan.FromSeconds(1));
            return null;
        };
        var evidence = await f.Run();
        Assert.Equal(DnsReadinessOutcome.TimedOut, evidence.Outcome);
        if (stage == "authority")
        {
            var endpoint = Assert.Single(Assert.Single(evidence.Nameservers).Endpoints);
            Assert.Equal(DnsAuthorityStatus.Unreachable, endpoint.Status);
            Assert.NotNull(endpoint.ObservedAtUtc);
        }
        Assert.Equal(0, f.Eligible);
    }

    [Theory]
    [InlineData(512, DnsReadinessOutcome.Ready)]
    [InlineData(513, DnsReadinessOutcome.LimitExceeded)]
    public async Task RecordLimitIncludesTruncatedFirstFrame(int count, DnsReadinessOutcome outcome)
    {
        var f = new Fixture
        {
            Respond = q => q.Type == DnsRecordType.TXT && q.Transport == DnsTransport.Udp ?
            new Reply { Count = count, Truncated = true } : null
        };
        var result = await f.Run();
        Assert.Equal(outcome, result.Outcome);
        Assert.Equal(count == 512 ? 1 : 0, f.Requests.Count(q => q.Transport == DnsTransport.Tcp));
    }

    [Fact]
    public async Task AllDiscoveryAndWireSendsConsumeTheirBudgets()
    {
        var f = new Fixture
        {
            Respond = q => q.Transport == DnsTransport.Udp ? new Reply { Truncated = true } :
            q.Type == DnsRecordType.TXT ? Fixture.Answers() : null
        };
        var o = f.Options(); o.Timeout = TimeSpan.FromMinutes(30);
        var result = await f.Checker(o).WaitAsync(Fixture.Owner, Fixture.Value);
        Assert.Equal(DnsReadinessReason.QueryLimit, result.Reason);
        Assert.Equal(2048, result.LogicalQueries);
        Assert.Equal(4096, f.Requests.Count);
        Assert.Equal(0, f.Eligible);
    }

    [Fact]
    public async Task WaitingNameserversCannotSendAfterDeadline()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var admitted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int direct = 0;
        var f = new Fixture
        {
            Respond = q => q.Type == DnsRecordType.NS ? Fixture.Answers(Enumerable.Range(1, 8)
            .Select(i => new Record(q.Name, q.Type, 1, $"ns{i}.test.")).ToArray()) : null
        };
        f.Before = async (q, ct) =>
        {
            if (q.Recursive) return;
            if (Interlocked.Increment(ref direct) == 4) admitted.SetResult();
            await gate.Task.WaitAsync(ct);
        };
        var run = f.Run();
        await admitted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        f.Advance(TimeSpan.FromSeconds(1));
        gate.SetResult();
        Assert.Equal(DnsReadinessOutcome.TimedOut, (await run).Outcome);
        Assert.Equal(4, f.Peak);
        Assert.Equal(4, direct);
    }

    [Fact]
    public async Task ConcurrentOperationsKeepCancellationAndSignalsSeparate()
    {
        var f = new Fixture();
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Before = async (q, ct) =>
        {
            if (q.Name == "_acme-challenge.cancel.test.") { waiting.TrySetResult(); await Task.Delay(Timeout.Infinite, ct); }
            await Task.Yield();
        };
        var checker = f.Checker();
        using var caller = new CancellationTokenSource();
        var cancelled = checker.WaitAsync("_acme-challenge.cancel.test.", Fixture.Value, caller.Token);
        var others = Enumerable.Range(1, 31).Select(_ => checker.WaitAsync(Fixture.Owner, Fixture.Value)).ToArray();
        await waiting.Task;
        caller.Cancel();
        Assert.Equal(caller.Token, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled)).CancellationToken);
        Assert.All(await Task.WhenAll(others), r => Assert.Equal(DnsReadinessOutcome.Ready, r.Outcome));
        Assert.Equal(31, f.Eligible);
        var unavailable = f.Checker(signal: () => throw new IOException());
        Assert.Equal(DnsReadinessOutcome.Ready, (await unavailable.WaitAsync(Fixture.Owner, Fixture.Value)).Outcome);
    }
}
