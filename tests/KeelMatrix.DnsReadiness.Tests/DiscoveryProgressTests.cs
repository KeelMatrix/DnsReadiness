using DnsClientX;
using Xunit;

namespace KeelMatrix.DnsReadiness.Tests;

public class DiscoveryProgressTests
{
    public static IEnumerable<object[]> Interruptions()
    {
        foreach (string generation in new[] { "initial", "retry", "confirmation" })
            foreach (string progress in new[] { "none", "link", "membership", "member-only" })
                foreach (bool silent in new[] { false, true })
                    yield return new object[] { generation, progress, silent };
    }

    [Theory, MemberData(nameof(Interruptions))]
    public async Task IncompleteDiscoveryKeepsLatestEvidence(string generation, string progress, bool silent)
    {
        const string target = "changed.example.test.";
        const string member = "new-ns.example.test.";
        var f = new Fixture();
        int attempt = 0;
        f.Respond = q =>
        {
            if (q.Name == Fixture.Owner && q.Type == DnsRecordType.CNAME) attempt++;
            if (generation != "initial" && attempt == 1)
                return generation == "retry" && !q.Recursive ? Fixture.Answers() : null;

            if ((progress is "link" or "membership") && q.Name == Fixture.Owner && q.Type == DnsRecordType.CNAME)
                return Fixture.Answers(new Record(q.Name, q.Type, 1, target));
            if (q.Type == DnsRecordType.NS) return Fixture.Answers(new Record(q.Name, q.Type, 1, member));
            if (q.Type != (progress is "membership" or "member-only" ? DnsRecordType.AAAA : DnsRecordType.CNAME)) return null;
            f.Advance(TimeSpan.FromMilliseconds(silent ? 1000 : 990) - f.Now);
            return new Reply { Code = 2 };
        };
        var result = await f.Run();
        bool prior = generation != "initial";
        Assert.Equal((DnsReadinessOutcome.TimedOut, DnsReadinessReason.DiscoveryUnavailable), (result.Outcome, result.Reason));
        Assert.Equal((prior ? Fixture.Owner : null, prior ? Fixture.Zone : null), (result.TargetOwner, result.Zone));
        Assert.Equal(prior ? 1 : 0, result.CompletedRounds);
        Assert.Equal(prior ? 1 : 0, f.Requests.Count(q => !q.Recursive));
        Assert.Equal(0, result.TopologyRestarts);
        Assert.Equal(progress is "link" or "membership" ? new[] { Fixture.Owner, target } : new[] { Fixture.Owner }, result.CnameChain);
        if (progress is "membership" or "member-only")
        {
            var ns = Assert.Single(result.Nameservers);
            Assert.Equal((member, DnsAuthorityStatus.AddressResolutionFailed), (ns.Name, ns.Status));
            Assert.Empty(ns.Endpoints);
        }
        else if (progress == "none" && prior)
        {
            var ns = Assert.Single(result.Nameservers);
            var endpoint = Assert.Single(ns.Endpoints);
            Assert.Equal(Fixture.Ns, ns.Name);
            Assert.Equal(generation == "retry" ? DnsAuthorityStatus.MissingValue : DnsAuthorityStatus.Matched, endpoint.Status);
            Assert.Equal(endpoint.Status, ns.Status);
        }
        else Assert.Empty(result.Nameservers);
        Assert.Equal(prior && progress == "none", result.ObservationStartedAtUtc.HasValue);
        Assert.Equal(prior && progress == "none", result.ObservationCompletedAtUtc.HasValue);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetryKeepsEarlierPartialViewUntilTheChainChanges(bool removeAlias)
    {
        const string target = "alias.example.test.";
        int attempt = 0;
        var f = new Fixture();
        f.Respond = q =>
        {
            if (q.Name == Fixture.Owner && q.Type == DnsRecordType.CNAME)
            {
                attempt++;
                if (attempt == 1) return Fixture.Answers(new Record(q.Name, q.Type, 1, target));
                if (removeAlias) return Fixture.Answers();
            }
            if (attempt == 1) return q.Type == DnsRecordType.AAAA ? new Reply { Code = 2 } : null;
            f.Advance(TimeSpan.FromSeconds(1) - f.Now);
            return new Reply { Code = 2 };
        };
        var result = await f.Run();
        Assert.Equal(DnsReadinessReason.DiscoveryUnavailable, result.Reason);
        Assert.Null(result.TargetOwner);
        Assert.Null(result.Zone);
        Assert.Equal(removeAlias ? new[] { Fixture.Owner } : new[] { Fixture.Owner, target }, result.CnameChain);
        if (removeAlias) Assert.Empty(result.Nameservers);
        else Assert.Equal(DnsAuthorityStatus.AddressResolutionFailed, Assert.Single(result.Nameservers).Status);
        Assert.Null(result.ObservationStartedAtUtc);
        Assert.Null(result.ObservationCompletedAtUtc);
        Assert.Equal(0, result.CompletedRounds);
        Assert.DoesNotContain(f.Requests, q => !q.Recursive);
    }

    public static IEnumerable<object[]> AddressOrder()
    {
        foreach (bool final in new[] { false, true })
            foreach (bool otherServer in new[] { false, true })
                foreach (bool deniedFirst in new[] { false, true })
                    foreach (string sibling in new[] { "failure", "empty", "query-timeout", "deadline" })
                        yield return new object[] { final, otherServer, deniedFirst, sibling };
    }

    [Theory, MemberData(nameof(AddressOrder))]
    public async Task KnownDenialStopsBeforeSibling(bool final, bool otherServer, bool deniedFirst, string sibling)
    {
        const string second = "z.example.test.";
        int generation = 0, siblingVisits = 0;
        var f = new Fixture();
        string deniedServer = otherServer && !deniedFirst ? second : Fixture.Ns;
        var deniedFamily = deniedFirst || otherServer ? DnsRecordType.A : DnsRecordType.AAAA;
        string denied = deniedFamily == DnsRecordType.A ? "127.0.0.1" : "::1";
        f.Respond = q =>
        {
            if (q.Type == DnsRecordType.CNAME) generation++;
            if (final && generation == 1) return null;
            if (otherServer && q.Type == DnsRecordType.NS)
                return Fixture.Answers(new Record(q.Name, q.Type, 1, second), new Record(q.Name, q.Type, 1, Fixture.Ns));
            if (q.Type == deniedFamily && q.Name == deniedServer) return Fixture.Answers(Fixture.Address(q.Name, denied));
            if (otherServer ? q.Name == deniedServer || q.Type != DnsRecordType.A : q.Type != (deniedFirst ? DnsRecordType.AAAA : DnsRecordType.A))
                return null;
            siblingVisits++;
            if (sibling == "query-timeout") f.Advance(TimeSpan.FromMilliseconds(900));
            if (sibling == "deadline") f.Advance(TimeSpan.FromSeconds(1));
            return new Reply { Code = sibling == "failure" ? 2 : 0 };
        };
        var result = await f.Run();
        bool learned = deniedFirst || sibling != "deadline";
        Assert.Equal(learned ? DnsReadinessReason.DestinationPolicy : DnsReadinessReason.DiscoveryUnavailable, result.Reason);
        Assert.Equal(deniedFirst ? 0 : 1, siblingVisits);
        Assert.Equal(final ? 1 : 0, f.Requests.Count(q => !q.Recursive));
        var endpoints = result.Nameservers.Single(n => n.Name == deniedServer).Endpoints;
        if (!learned) { Assert.Empty(endpoints); return; }
        var endpoint = Assert.Single(endpoints);
        Assert.Equal((denied, DnsAuthorityStatus.NotAttempted), (endpoint.Address, endpoint.Status));
        Assert.Null(endpoint.Transport);
        Assert.Null(endpoint.ObservedAtUtc);
        Assert.Null(endpoint.DnsResponseCode);
        Assert.Equal(TimeSpan.Zero, endpoint.Elapsed);
    }
}
