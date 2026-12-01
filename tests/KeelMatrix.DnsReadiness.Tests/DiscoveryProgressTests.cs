using DnsClientX;
using Xunit;

namespace KeelMatrix.DnsReadiness.Tests;

public class DiscoveryProgressTests
{
    private const string Seed = "edge.example.test.";
    private const string Changed = "next.example.test.";

    public static IEnumerable<object[]> TailAliases()
    {
        foreach (string stage in new[] { "initial", "retry", "confirmation" })
            foreach (var phase in new[] { DnsRecordType.CNAME, DnsRecordType.SOA, DnsRecordType.NS })
            {
                foreach (bool prefix in new[] { false, true })
                    foreach (int code in new[] { 0, 3 })
                        foreach (bool duplicate in new[] { false, true })
                            foreach (string interruption in new[] { "failure", "deadline" })
                                yield return new object[] { stage, phase, prefix, code, duplicate, interruption };
                yield return new object[] { stage, phase, true, 0, false, "late-answer" };
                yield return new object[] { stage, phase, true, 0, false, "last-millisecond" };
            }
    }

    [Theory, MemberData(nameof(TailAliases))]
    public async Task InterruptedTailAliasKeepsOnlyCurrentEvidence(string stage, DnsRecordType phase,
        bool prefix, int code, bool duplicate, string interruption)
    {
        var f = new Fixture();
        string tail = prefix ? Seed : Fixture.Owner;
        bool prior = stage != "initial", delivered = false;
        int attempt = 0;
        f.Respond = q =>
        {
            if (delivered)
            {
                if (interruption == "deadline") f.Advance(TimeSpan.FromSeconds(1) - f.Now);
                return new Reply { Code = 2 };
            }
            if (q.Type == DnsRecordType.CNAME && q.Name == Fixture.Owner)
            {
                attempt++;
                if (prefix) return Fixture.Answers(new Record(q.Name, q.Type, 1, Seed));
            }
            if (attempt == (prior ? 2 : 1) && q.Name == tail && q.Type == phase)
            {
                delivered = true;
                if (interruption == "late-answer") f.Advance(TimeSpan.FromSeconds(1) - f.Now);
                if (interruption == "last-millisecond") f.Advance(TimeSpan.FromMilliseconds(999) - f.Now);
                var first = new Record(q.Name, DnsRecordType.CNAME, 1, Changed);
                var copy = new Record(q.Name, DnsRecordType.CNAME, 1, Changed.ToUpperInvariant().TrimEnd('.'));
                var reply = duplicate ? Fixture.Answers(first, copy) : Fixture.Answers(first);
                reply.Code = code;
                return reply;
            }
            if (q.Type == DnsRecordType.SOA && q.Name == tail) return Fixture.Answers(new Record(tail, q.Type, 1, ""));
            if (q.Type == DnsRecordType.NS) return Fixture.Answers(new Record(tail, q.Type, 1, Fixture.Ns));
            if (q.Type == DnsRecordType.TXT && stage == "retry") return Fixture.Answers();
            return null;
        };

        var options = f.Options();
        options.QueryTimeout = options.Timeout;
        var result = await f.Checker(options).WaitAsync(Fixture.Owner, Fixture.Value);
        bool accepted = interruption != "late-answer";
        var chain = new List<string> { Fixture.Owner };
        if (prefix) chain.Add(Seed);
        if (accepted) chain.Add(Changed);
        Assert.True(delivered);
        Assert.Equal((DnsReadinessOutcome.TimedOut, DnsReadinessReason.DiscoveryUnavailable), (result.Outcome, result.Reason));
        Assert.Equal(Fixture.Owner, result.OriginalOwner);
        Assert.Equal((prior ? tail : null, prior ? tail : null), (result.TargetOwner, result.Zone));
        Assert.Equal(chain, result.CnameChain);
        Assert.Equal(prior ? 1 : 0, f.Requests.Count(q => !q.Recursive));
        Assert.Equal((prior ? 1 : 0, f.Requests.Count, 0), (result.CompletedRounds, result.LogicalQueries, result.TopologyRestarts));
        Assert.Equal(DateTimeOffset.UnixEpoch, result.StartedAtUtc);
        Assert.Equal(TimeSpan.FromSeconds(1), result.Elapsed);
        Assert.Equal(result.StartedAtUtc + result.Elapsed, result.CompletedAtUtc);
        if (!accepted && prior)
        {
            var ns = Assert.Single(result.Nameservers);
            var endpoint = Assert.Single(ns.Endpoints);
            Assert.Equal((Fixture.Ns, stage == "retry" ? DnsAuthorityStatus.MissingValue : DnsAuthorityStatus.Matched), (ns.Name, ns.Status));
            Assert.Equal(("8.8.8.8", ns.Status), (endpoint.Address, endpoint.Status));
            Assert.Equal(result.StartedAtUtc, result.ObservationStartedAtUtc);
            Assert.Equal(result.StartedAtUtc, result.ObservationCompletedAtUtc);
        }
        else
        {
            Assert.Empty(result.Nameservers);
            Assert.Null(result.ObservationStartedAtUtc);
            Assert.Null(result.ObservationCompletedAtUtc);
        }
    }

    [Theory]
    [InlineData(DnsRecordType.CNAME, 1)]
    [InlineData(DnsRecordType.SOA, 0)]
    [InlineData(DnsRecordType.NS, 0)]
    public async Task ChangedConfirmationRequiresFreshTxtRound(DnsRecordType phase, int restarts)
    {
        var f = new Fixture();
        int discovery = 0;
        bool changed = false;
        DateTimeOffset? freshStart = null, freshEnd = null;
        f.Respond = q =>
        {
            if (q.Type == DnsRecordType.CNAME && q.Name == Fixture.Owner) discovery++;
            if (discovery == 2 && q.Type == phase && q.Name == Fixture.Owner) changed = true;
            if (changed && q.Name == Fixture.Owner && (q.Type == phase || q.Type == DnsRecordType.CNAME))
                return Fixture.Answers(new Record(q.Name, DnsRecordType.CNAME, 1, Changed));
            if (q.Type is DnsRecordType.SOA or DnsRecordType.NS)
                return Fixture.Answers(new Record(q.Name, q.Type, 1, q.Type == DnsRecordType.NS ? Fixture.Ns : ""));
            if (q.Type == DnsRecordType.TXT)
            {
                if (q.Name == Changed) freshStart = f.UtcNow;
                f.Advance(TimeSpan.FromMilliseconds(10));
                if (q.Name == Changed) freshEnd = f.UtcNow;
            }
            return null;
        };
        var result = await f.Run();
        Assert.Equal((DnsReadinessOutcome.Ready, Changed, Changed), (result.Outcome, result.TargetOwner, result.Zone));
        Assert.Equal(new[] { Fixture.Owner, Changed }, result.CnameChain);
        Assert.Equal(new[] { Fixture.Owner, Changed }, f.Requests.Where(q => !q.Recursive).Select(q => q.Name));
        Assert.NotNull(freshStart);
        Assert.Equal((freshStart, freshEnd), (result.ObservationStartedAtUtc, result.ObservationCompletedAtUtc));
        var ns = Assert.Single(result.Nameservers);
        var endpoint = Assert.Single(ns.Endpoints);
        Assert.Equal((Fixture.Ns, DnsAuthorityStatus.Matched), (ns.Name, ns.Status));
        Assert.Equal(("8.8.8.8", ns.Status, freshEnd), (endpoint.Address, endpoint.Status, endpoint.ObservedAtUtc));
        Assert.Equal((2, f.Requests.Count, restarts), (result.CompletedRounds, result.LogicalQueries, result.TopologyRestarts));
        Assert.Equal(DnsRecordType.AAAA, f.Requests.Last().Type);
    }

    public static IEnumerable<object[]> Interruptions()
    {
        foreach (string generation in new[] { "initial", "retry", "confirmation" })
            foreach (string progress in new[] { "none", "link", "membership", "member-only" })
                foreach (bool silent in new[] { false, true })
                    yield return new object[] { generation, progress, silent };
    }

    [Theory]
    [InlineData(DnsRecordType.SOA, false)]
    [InlineData(DnsRecordType.NS, false)]
    [InlineData(DnsRecordType.SOA, true)]
    [InlineData(DnsRecordType.NS, true)]
    public async Task PartialHintReplacesAMatchedPathOnlyWhenItDiverges(DnsRecordType phase, bool diverges)
    {
        const string other = "other.example.test.";
        var f = new Fixture();
        int attempt = 0;
        f.Respond = q =>
        {
            if (q.Type == DnsRecordType.CNAME && q.Name == Fixture.Owner) attempt++;
            if (attempt > 2) return new Reply { Code = 2 };
            if (attempt == 1 && q.Type == DnsRecordType.CNAME && q.Name != Changed)
                return Fixture.Answers(new Record(q.Name, q.Type, 1, q.Name == Fixture.Owner ? Seed : Changed));
            if (attempt == 2 && q.Type == phase)
                return Fixture.Answers(new Record(q.Name, DnsRecordType.CNAME, 1, diverges ? other : Seed));
            if (q.Type is DnsRecordType.SOA or DnsRecordType.NS)
                return Fixture.Answers(new Record(q.Name, q.Type, 1, q.Type == DnsRecordType.NS ? Fixture.Ns : ""));
            return null;
        };
        var result = await f.Run();
        Assert.Equal((DnsReadinessReason.DiscoveryUnavailable, Changed, Changed), (result.Reason, result.TargetOwner, result.Zone));
        Assert.Equal(diverges ? new[] { Fixture.Owner, other } : new[] { Fixture.Owner, Seed, Changed }, result.CnameChain);
        Assert.Equal((1, f.Requests.Count, 0), (result.CompletedRounds, result.LogicalQueries, result.TopologyRestarts));
        Assert.Single(f.Requests, q => !q.Recursive);
        Assert.Equal(!diverges, result.ObservationStartedAtUtc.HasValue);
        Assert.Equal(!diverges, result.ObservationCompletedAtUtc.HasValue);
        if (diverges) Assert.Empty(result.Nameservers);
        else Assert.Equal(DnsAuthorityStatus.Matched, Assert.Single(Assert.Single(result.Nameservers).Endpoints).Status);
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
