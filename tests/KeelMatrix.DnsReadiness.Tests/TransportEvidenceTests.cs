using DnsClientX;
using Xunit;

namespace KeelMatrix.DnsReadiness.Tests;

public class TransportEvidenceTests
{
    public static IEnumerable<object[]> Completions()
    {
        foreach (bool tcp in new[] { false, true })
            foreach (bool atDeadline in new[] { false, true })
                foreach (string response in new[] { "reply", "eof", "format", "unavailable" })
                    yield return new object[] { tcp, atDeadline, response };
    }

    [Theory, MemberData(nameof(Completions))]
    public async Task EveryStartedRouteHasCompletionEvidence(bool tcp, bool atDeadline, string response)
    {
        var f = new Fixture();
        f.Respond = q =>
        {
            if (q.Recursive) return null;
            if (tcp && q.Transport == DnsTransport.Udp) return new Reply { Truncated = true };
            f.Advance(TimeSpan.FromMilliseconds(atDeadline ? 1000 : 990));
            return response switch
            {
                "eof" => throw new EndOfStreamException(),
                "format" => throw new AggregateException(new FormatException()),
                "unavailable" => throw new AggregateException(new IOException()),
                _ => null
            };
        };
        var options = f.Options();
        options.QueryTimeout = options.Timeout;
        var result = await f.Checker(options).WaitAsync(Fixture.Owner, Fixture.Value);
        var ns = Assert.Single(result.Nameservers);
        var endpoint = Assert.Single(ns.Endpoints);
        var status = response switch
        {
            "eof" or "format" => DnsAuthorityStatus.InvalidResponse,
            "reply" when !atDeadline => DnsAuthorityStatus.Matched,
            _ => DnsAuthorityStatus.Unreachable
        };
        var elapsed = TimeSpan.FromMilliseconds(atDeadline ? 1000 : 990);
        Assert.Equal(status, ns.Status);
        Assert.Equal(status, endpoint.Status);
        Assert.Equal(tcp ? DnsTransport.Tcp : DnsTransport.Udp, endpoint.Transport);
        Assert.Equal(response == "reply" && !atDeadline ? 0 : (int?)null, endpoint.DnsResponseCode);
        Assert.Equal(DateTimeOffset.UnixEpoch + elapsed, endpoint.ObservedAtUtc);
        Assert.Equal(elapsed, endpoint.Elapsed);
        Assert.Equal(atDeadline ? 0 : 1, result.CompletedRounds);
        Assert.Equal(tcp ? 2 : 1, f.Requests.Count(q => !q.Recursive));
    }

    [Fact]
    public async Task ExpiryThroughFallbackAdmissionRecordsOnlyStartedTransports()
    {
        var lastSends = new HashSet<DnsTransport>();
        for (int cutoff = 1; cutoff <= 8; cutoff++)
        {
            var f = new Fixture();
            int reads = 0;
            f.Respond = q =>
            {
                if (q.Recursive) return null;
                if (q.Transport == DnsTransport.Tcp)
                {
                    f.OnTimeRead = null;
                    f.Advance(TimeSpan.FromSeconds(1));
                    throw new IOException();
                }
                f.OnTimeRead = () =>
                {
                    if (++reads != cutoff) return;
                    f.OnTimeRead = null;
                    f.Advance(TimeSpan.FromSeconds(1));
                };
                return new Reply { Truncated = true };
            };
            var result = await f.Run();
            Assert.Equal(DnsReadinessReason.Deadline, result.Reason);
            var endpoint = Assert.Single(Assert.Single(result.Nameservers).Endpoints);
            var last = f.Requests.Last(q => !q.Recursive).Transport;
            lastSends.Add(last);
            Assert.Equal((DnsAuthorityStatus.Unreachable, last), (endpoint.Status, endpoint.Transport));
            Assert.NotNull(endpoint.ObservedAtUtc);
            Assert.Equal(0, result.CompletedRounds);
        }
        Assert.Equal(2, lastSends.Count);
    }

    [Fact]
    public async Task RecordLimitDrainsStartedPeerAndLeavesQueuedRoutesUntouched()
    {
        var f = new Fixture();
        var admitted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int direct = 0, drained = 0;
        f.Before = async (q, ct) =>
        {
            if (q.Recursive) return;
            if (Interlocked.Increment(ref direct) == 4) admitted.SetResult();
            if (q.Endpoint.Address.ToString() == "9.9.9.1")
                await admitted.Task.WaitAsync(TimeSpan.FromSeconds(3));
            else
            {
                try { await Task.Delay(Timeout.Infinite, ct); }
                finally { Interlocked.Increment(ref drained); }
            }
        };
        f.Respond = q => q.Type switch
        {
            DnsRecordType.NS => Fixture.Answers(Enumerable.Range(1, 6).Select(i => new Record(q.Name, q.Type, 1, $"ns{i}.test.")).ToArray()),
            DnsRecordType.A => Fixture.Answers(Fixture.Address(q.Name, "9.9.9." + q.Name[2])),
            DnsRecordType.TXT => new Reply { Count = 513 },
            _ => null
        };
        var result = await f.Run();
        Assert.Equal(DnsReadinessReason.RecordLimit, result.Reason);
        Assert.Equal((4, 3, 0), (direct, drained, result.CompletedRounds));
        var endpoints = result.Nameservers.Select(ns => Assert.Single(ns.Endpoints)).ToArray();
        Assert.Equal(DnsAuthorityStatus.InvalidResponse, endpoints[0].Status);
        Assert.Equal(0, endpoints[0].DnsResponseCode);
        Assert.All(endpoints.Skip(1).Take(3), ep => Assert.Equal(DnsAuthorityStatus.Unreachable, ep.Status));
        Assert.All(endpoints.Take(4), ep => { Assert.Equal(DnsTransport.Udp, ep.Transport); Assert.NotNull(ep.ObservedAtUtc); });
        Assert.All(endpoints.Skip(4), ep =>
        {
            Assert.Equal(DnsAuthorityStatus.NotAttempted, ep.Status);
            Assert.Null(ep.Transport);
            Assert.Null(ep.ObservedAtUtc);
            Assert.Null(ep.DnsResponseCode);
            Assert.Equal(TimeSpan.Zero, ep.Elapsed);
        });
    }
}
