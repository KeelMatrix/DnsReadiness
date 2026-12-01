using DnsClientX;
using Xunit;

namespace KeelMatrix.DnsReadiness.Tests;

public class OperationTests
{
    [Theory]
    [InlineData(1000, 0, 28, 4, DnsReadinessReason.Deadline)] // Last poll delay reaches the deadline.
    [InlineData(1000, 28, 28, 3, DnsReadinessReason.Deadline)] // Fourth TXT is still in flight.
    [InlineData(1001, 29, 29, 4, DnsReadinessReason.DiscoveryUnavailable)] // First CNAME of the retry.
    [InlineData(1100, 31, 31, 4, DnsReadinessReason.DiscoveryUnavailable)] // Zone SOA in the same retry.
    public async Task UnreachableRouteTimeoutRetainsEvidenceForItsPhase(int timeoutMs, int expireAtQuery,
        int expectedQueries, int completedRounds, DnsReadinessReason reason)
    {
        var f = new Fixture();
        var options = f.Options();
        options.Timeout = TimeSpan.FromMilliseconds(timeoutMs);
        const string address = "127.0.0.2";
        options.AllowedNonPublicAuthoritativeAddresses = new[] { System.Net.IPAddress.Parse(address) };
        f.Respond = request =>
        {
            if (f.Requests.Count == expireAtQuery) f.Advance(options.Timeout - f.Now);
            if (!request.Recursive) throw new IOException();
            if (request.Type == DnsRecordType.A) return Fixture.Answers(Fixture.Address(request.Name, address));
            return null;
        };

        var result = await f.Checker(options).WaitAsync(Fixture.Owner, Fixture.Value);
        Assert.Equal((DnsReadinessOutcome.TimedOut, reason), (result.Outcome, result.Reason));
        Assert.Equal((expectedQueries, completedRounds, 0), (result.LogicalQueries, result.CompletedRounds, result.TopologyRestarts));
        Assert.Equal(expectedQueries, f.Requests.Count);
        Assert.Equal(4, f.Requests.Count(r => r.Type == DnsRecordType.TXT && !r.Recursive));
        Assert.Equal((Fixture.Owner, Fixture.Zone), (result.TargetOwner, result.Zone));
        Assert.Equal(options.Timeout, result.Elapsed);
        var start = DateTimeOffset.UnixEpoch.AddMilliseconds(750);
        bool interrupted = completedRounds == 3;
        Assert.Equal(start, result.ObservationStartedAtUtc);
        Assert.Equal(interrupted ? (DateTimeOffset?)null : start, result.ObservationCompletedAtUtc);
        var server = Assert.Single(result.Nameservers);
        Assert.Equal((Fixture.Ns, DnsAuthorityStatus.Unreachable), (server.Name, server.Status));
        var endpoint = Assert.Single(server.Endpoints);
        Assert.Equal((address, DnsAuthorityStatus.Unreachable), (endpoint.Address, endpoint.Status));
        Assert.Equal(DnsTransport.Udp, endpoint.Transport);
        Assert.Equal(interrupted ? result.CompletedAtUtc : start, endpoint.ObservedAtUtc);
    }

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

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CompletionChecksTimeAndCallerAfterSnapshot(bool cancel, bool expire)
    {
        using var caller = new CancellationTokenSource();
        var f = new Fixture();
        int discovery = 0;
        f.Respond = q =>
        {
            if (q.Type == DnsRecordType.CNAME) discovery++;
            if (discovery == 2 && q.Type == DnsRecordType.AAAA) f.OnUtcRead = () =>
            {
                f.OnUtcRead = null;
                f.Advance(TimeSpan.FromMilliseconds(expire ? 1000 : 20));
                if (cancel) caller.Cancel();
            };
            return null;
        };
        var run = f.Checker().WaitAsync(Fixture.Owner, Fixture.Value, caller.Token);
        if (cancel)
            Assert.Equal(caller.Token, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run)).CancellationToken);
        else
        {
            var result = await run;
            Assert.Equal(expire ? DnsReadinessOutcome.TimedOut : DnsReadinessOutcome.Ready, result.Outcome);
            Assert.Equal(TimeSpan.FromMilliseconds(expire ? 1000 : 20), result.Elapsed);
            Assert.Equal(result.Elapsed, result.CompletedAtUtc - result.StartedAtUtc);
        }
        await f.AssertSignals(cancel || expire ? 0 : 1);
    }

    [Theory]
    [InlineData(false, 512)]
    [InlineData(false, 513)]
    [InlineData(true, 512)]
    [InlineData(true, 513)]
    public async Task EndpointEvidenceSurvivesRecordLimit(bool tcp, int count)
    {
        var f = new Fixture
        {
            Respond = q =>
        {
            if (q.Type == DnsRecordType.A)
                return Fixture.Answers(Fixture.Address(q.Name, "9.9.9.1"), Fixture.Address(q.Name, "9.9.9.2"));
            if (q.Recursive) return null;
            if (tcp && q.Transport == DnsTransport.Udp) return new Reply { Truncated = true };
            var reply = Fixture.Default(q);
            reply.Count = count;
            return reply;
        }
        };
        var result = await f.Run();
        var ns = Assert.Single(result.Nameservers);
        var first = ns.Endpoints[0];
        Assert.Equal(count == 513 ? DnsReadinessReason.RecordLimit : DnsReadinessReason.None, result.Reason);
        Assert.Equal(count == 513 ? DnsAuthorityStatus.InvalidResponse : DnsAuthorityStatus.Matched, first.Status);
        Assert.Equal(first.Status, ns.Status);
        Assert.Equal(tcp ? DnsTransport.Tcp : DnsTransport.Udp, first.Transport);
        Assert.NotNull(first.ObservedAtUtc);
        Assert.Equal(0, first.DnsResponseCode);
        Assert.Null(ns.Endpoints[1].ObservedAtUtc);
        Assert.Equal(DnsAuthorityStatus.NotAttempted, ns.Endpoints[1].Status);
        Assert.Equal(tcp ? 2 : 1, f.Requests.Count(q => !q.Recursive));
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
        var releasePeers = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Before = async (q, ct) =>
        {
            if (q.Name == "_acme-challenge.cancel.test.") { waiting.TrySetResult(); await Task.Delay(Timeout.Infinite, ct); }
            await releasePeers.Task.WaitAsync(ct);
        };
        var options = f.Options();
        options.Timeout = TimeSpan.FromSeconds(30);
        options.QueryTimeout = TimeSpan.FromSeconds(10);
        var checker = f.Checker(options);
        using var caller = new CancellationTokenSource();
        var cancelled = checker.WaitAsync("_acme-challenge.cancel.test.", Fixture.Value, caller.Token);
        var others = Enumerable.Range(1, 31).Select(_ => checker.WaitAsync(Fixture.Owner, Fixture.Value)).ToArray();
        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(3));
        caller.Cancel();
        releasePeers.SetResult();
        Assert.Equal(caller.Token, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled)).CancellationToken);
        Assert.All(await Task.WhenAll(others), r => Assert.Equal(DnsReadinessOutcome.Ready, r.Outcome));
        await f.AssertSignals(31);
        var unavailable = f.Checker(signal: () => throw new IOException());
        Assert.Equal(DnsReadinessOutcome.Ready, (await unavailable.WaitAsync(Fixture.Owner, Fixture.Value)).Outcome);
    }
}
