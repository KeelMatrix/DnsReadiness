using DnsClientX;
using Xunit;

namespace KeelMatrix.DnsReadiness.Tests;

public class PublicationTests
{
    public static IEnumerable<object[]> Boundaries()
    {
        foreach (var outcome in Enum.GetValues<DnsReadinessOutcome>())
            foreach (int completion in new[] { 999, 1000, 1001 })
                foreach (bool cancel in new[] { false, true })
                    yield return new object[] { outcome, completion, cancel };
    }

    [Theory, MemberData(nameof(Boundaries))]
    public async Task PublicationArbitratesEveryOutcome(DnsReadinessOutcome proposed, int completion, bool cancel)
    {
        using var caller = new CancellationTokenSource();
        var f = new Fixture();
        bool hookRan = false;
        int generation = 0;
        f.Respond = q =>
        {
            if (q.Type == DnsRecordType.CNAME) generation++;
            bool closing = proposed switch
            {
                DnsReadinessOutcome.Ready => generation == 2 && q.Type == DnsRecordType.AAAA,
                DnsReadinessOutcome.DestinationBlocked => q.Type == DnsRecordType.A,
                _ => q.Type == DnsRecordType.CNAME
            };
            if (!closing) return null;
            if (proposed == DnsReadinessOutcome.TimedOut) f.Advance(TimeSpan.FromSeconds(1));
            f.OnUtcRead = () =>
            {
                f.OnUtcRead = null;
                hookRan = true;
                f.Advance(TimeSpan.FromMilliseconds(Math.Max(completion, f.Now.TotalMilliseconds)) - f.Now);
                if (cancel) caller.Cancel();
            };
            return proposed switch
            {
                DnsReadinessOutcome.InvalidDiscovery => Fixture.Answers(new Record(q.Name, q.Type, 1, "-bad.test.")),
                DnsReadinessOutcome.LimitExceeded => new Reply { Count = 513 },
                DnsReadinessOutcome.DestinationBlocked => Fixture.Answers(Fixture.Address(q.Name, "127.0.0.1")),
                _ => null
            };
        };
        var wait = f.Checker().WaitAsync(Fixture.Owner, Fixture.Value, caller.Token);
        if (cancel)
        {
            var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
            Assert.Equal(caller.Token, error.CancellationToken);
        }
        else
        {
            var result = await wait;
            caller.Cancel();
            var outcome = completion >= 1000 ? DnsReadinessOutcome.TimedOut : proposed;
            var reason = outcome switch
            {
                DnsReadinessOutcome.InvalidDiscovery => DnsReadinessReason.UnsupportedName,
                DnsReadinessOutcome.DestinationBlocked => DnsReadinessReason.DestinationPolicy,
                DnsReadinessOutcome.LimitExceeded => DnsReadinessReason.RecordLimit,
                DnsReadinessOutcome.TimedOut => proposed == DnsReadinessOutcome.Ready ? DnsReadinessReason.Deadline : DnsReadinessReason.DiscoveryUnavailable,
                _ => DnsReadinessReason.None
            };
            Assert.Equal((outcome, reason), (result.Outcome, result.Reason));
            Assert.Same(result, await wait);
            Assert.Equal(f.Now, result.Elapsed);
            Assert.Equal(result.Elapsed, result.CompletedAtUtc - result.StartedAtUtc);
            if (proposed == DnsReadinessOutcome.DestinationBlocked)
                Assert.Equal("127.0.0.1", Assert.Single(Assert.Single(result.Nameservers).Endpoints).Address);
        }
        Assert.True(hookRan);
        await f.AssertSignals(!cancel && proposed == DnsReadinessOutcome.Ready && completion < 1000 ? 1 : 0);
    }
}
