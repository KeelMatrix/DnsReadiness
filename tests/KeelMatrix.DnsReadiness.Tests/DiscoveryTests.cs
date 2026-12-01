using DnsClientX;
using Xunit;

namespace KeelMatrix.DnsReadiness.Tests;

public class DiscoveryTests
{
    private static Record Alias(string owner, string target) => new(owner, DnsRecordType.CNAME, 1, target);

    [Theory]
    [InlineData(DnsRecordType.CNAME, "-leading.test.", false)]
    [InlineData(DnsRecordType.CNAME, "alias.trailing-.test.", true)]
    [InlineData(DnsRecordType.NS, "ns.-leading.test.", true)]
    [InlineData(DnsRecordType.NS, "ns.trailing-.", false)]
    public async Task RejectsEdgeHyphenBeforeFollowingTarget(DnsRecordType type, string target, bool duringConfirmation)
    {
        int discoveries = 0;
        var f = new Fixture
        {
            Respond = q =>
            {
                if (q.Type == DnsRecordType.CNAME && q.Name == Fixture.Owner) discoveries++;
                return q.Type == type && discoveries == (duringConfirmation ? 2 : 1)
                    ? Fixture.Answers(new Record(q.Name, type, 1, target))
                    : null;
            }
        };
        var result = await f.Run();
        Assert.Equal((DnsReadinessOutcome.InvalidDiscovery, DnsReadinessReason.UnsupportedName), (result.Outcome, result.Reason));
        Assert.Equal(type, f.Requests.Last().Type);
        Assert.DoesNotContain(f.Requests, q => q.Name == target);
        Assert.Equal(duringConfirmation ? 1 : 0, result.CompletedRounds);
        Assert.Equal(0, f.Eligible);
    }

    [Fact]
    public async Task InternalHyphensWorkThroughoutDiscoveryAndConfirmation()
    {
        const string owner = "_acme-challenge.a--b.test.";
        const string zone = "xn--bcher-kva.test.";
        const string target = "_txt-01." + zone;
        const string ns = "ns-1." + zone;
        var f = new Fixture
        {
            Respond = q => q.Type switch
            {
                DnsRecordType.CNAME when q.Name == owner => Fixture.Answers(Alias(owner, target), Alias("other.test.", "-unused.test.")),
                DnsRecordType.SOA when q.Name == zone => Fixture.Answers(new Record(zone, q.Type, 1, "")),
                DnsRecordType.NS => Fixture.Answers(new Record(zone, q.Type, 1, ns), new Record(zone, q.Type, 3, "unused-.test.")),
                _ => null
            }
        };
        var result = await f.Checker().WaitAsync(owner.ToUpperInvariant().TrimEnd('.'), Fixture.Value);
        Assert.Equal(DnsReadinessOutcome.Ready, result.Outcome);
        Assert.Equal(new[] { owner, target }, result.CnameChain);
        Assert.Equal(zone, result.Zone);
        Assert.Equal(ns, Assert.Single(result.Nameservers).Name);
        Assert.Contains(f.Requests, q => q.Type == DnsRecordType.TXT && q.Name == target);
    }

    [Theory]
    [InlineData(0, DnsReadinessOutcome.Ready)]
    [InlineData(8, DnsReadinessOutcome.Ready)]
    [InlineData(9, DnsReadinessOutcome.LimitExceeded)]
    public async Task ExactCnameLinkBudget(int links, DnsReadinessOutcome outcome)
    {
        var path = new[] { Fixture.Owner }.Concat(Enumerable.Range(1, links).Select(i => $"c{i}.example.test.")).ToArray();
        var f = new Fixture
        {
            Respond = q =>
            {
                int i = Array.IndexOf(path, q.Name);
                return q.Type == DnsRecordType.CNAME && i >= 0 && i + 1 < path.Length ?
                    Fixture.Answers(Alias(q.Name, path[i + 1]), Alias(q.Name, path[i + 1].ToUpperInvariant())) : null;
            }
        };
        var result = await f.Run();
        Assert.Equal(outcome, result.Outcome);
        if (links <= 8) Assert.Equal(path, result.CnameChain);
        else Assert.Equal(DnsReadinessReason.CnameLimit, result.Reason);
    }

    [Theory]
    [InlineData("cycle", DnsReadinessReason.CnameCycle)]
    [InlineData("conflict", DnsReadinessReason.ConflictingCname)]
    [InlineData("dname", DnsReadinessReason.UnsupportedAlias)]
    [InlineData("ns-alias", DnsReadinessReason.UnsupportedAlias)]
    [InlineData("invalid", DnsReadinessReason.UnsupportedName)]
    public async Task InvalidDiscoveryStopsBeforeAuthority(string variant, DnsReadinessReason reason)
    {
        var f = new Fixture
        {
            Respond = q => (variant, q.Type) switch
            {
                ("cycle", DnsRecordType.CNAME) => Fixture.Answers(Alias(q.Name, q.Name.ToUpperInvariant())),
                ("conflict", DnsRecordType.CNAME) => Fixture.Answers(Alias(q.Name, "a.test."), Alias(q.Name, "b.test.")),
                ("dname", DnsRecordType.CNAME) => Fixture.Answers(new Record("test.", DnsRecordType.DNAME, 1, "new.")),
                ("ns-alias", DnsRecordType.AAAA) => Fixture.Answers(Alias(q.Name, "alias.test.")),
                ("invalid", DnsRecordType.NS) => Fixture.Answers(new Record(Fixture.Zone, q.Type, 1, "ns_1.test.")),
                _ => null
            }
        };
        var result = await f.Run();
        Assert.Equal((DnsReadinessOutcome.InvalidDiscovery, reason), (result.Outcome, result.Reason));
        Assert.DoesNotContain(f.Requests, q => !q.Recursive);
    }

    [Theory]
    [InlineData(0, DnsReadinessOutcome.TimedOut)]
    [InlineData(16, DnsReadinessOutcome.Ready)]
    [InlineData(17, DnsReadinessOutcome.LimitExceeded)]
    public async Task CompleteNameserverSet(int count, DnsReadinessOutcome outcome)
    {
        var f = new Fixture
        {
            Respond = q => q.Type == DnsRecordType.NS ?
            Fixture.Answers(Enumerable.Range(0, count).Select(i => new Record(q.Name, q.Type, 1, $"ns{i}.test."))
                .Append(new Record("unrelated.", q.Type, 1, "foreign.test."))
                .Append(new Record(q.Name, q.Type, 3, "chaos.test.")).ToArray()) : null
        };
        var result = await f.Run();
        Assert.Equal(outcome, result.Outcome);
        if (outcome == DnsReadinessOutcome.Ready) Assert.Equal(count, result.Nameservers.Count);
    }

    [Theory]
    [InlineData(0, DnsReadinessOutcome.TimedOut)]
    [InlineData(8, DnsReadinessOutcome.Ready)]
    [InlineData(9, DnsReadinessOutcome.LimitExceeded)]
    public async Task CompleteAddressSet(int count, DnsReadinessOutcome outcome)
    {
        var f = new Fixture
        {
            Respond = q => q.Type == DnsRecordType.A ? Fixture.Answers(Enumerable.Range(1, count)
            .Select(i => Fixture.Address(q.Name, $"9.9.9.{i}"))
            .Append(Fixture.Address("foreign.", "127.0.0.1"))
            .Append(new Record(q.Name, q.Type, 3, "127.0.0.1", new byte[] { 127, 0, 0, 1 })).ToArray()) : null
        };
        var result = await f.Run();
        Assert.Equal(outcome, result.Outcome);
        if (count <= 8) Assert.Equal(count, result.Nameservers.Single().Endpoints.Count);
    }

    [Theory]
    [InlineData(DnsRecordType.A)]
    [InlineData(DnsRecordType.AAAA)]
    [InlineData(DnsRecordType.SOA)]
    public async Task TemporaryDiscoveryFailureDoesNotSkipEvidence(DnsRecordType type)
    {
        var f = new Fixture { Respond = q => q.Type == type ? new Reply { Code = 2 } : null };
        var result = await f.Run();
        Assert.Equal(DnsReadinessReason.DiscoveryUnavailable, result.Reason);
        Assert.DoesNotContain(f.Requests, q => !q.Recursive);
        if (type == DnsRecordType.SOA) Assert.DoesNotContain(f.Requests, q => q.Type == type && q.Name == Fixture.Zone);
        else Assert.Equal(DnsAuthorityStatus.AddressResolutionFailed, result.Nameservers.Single().Status);
    }

    [Theory]
    [InlineData("target")]
    [InlineData("chain")]
    [InlineData("zone")]
    [InlineData("member")]
    [InlineData("address")]
    public async Task ChangedConfirmationDiscardsRound(string difference)
    {
        int generation = 0;
        var f = new Fixture
        {
            Respond = q =>
            {
                if (q.Type == DnsRecordType.CNAME && q.Name == Fixture.Owner) generation++;
                bool changed = generation >= 2;
                if (difference == "chain" && q.Type == DnsRecordType.CNAME)
                {
                    if (q.Name == Fixture.Owner) return Fixture.Answers(Alias(q.Name, changed ? "via.example.test." : "target.example.test."));
                    if (q.Name == "via.example.test.") return Fixture.Answers(Alias(q.Name, "target.example.test."));
                }
                if (changed && difference == "target" && q.Type == DnsRecordType.CNAME && q.Name == Fixture.Owner)
                    return Fixture.Answers(Alias(q.Name, "new.example.test."));
                if (changed && difference == "zone" && q.Type == DnsRecordType.SOA)
                    return q.Name == "test." ? Fixture.Answers(new Record(q.Name, q.Type, 1, "")) : Fixture.Answers();
                if (q.Type == DnsRecordType.NS) return Fixture.Answers(new Record(q.Name, q.Type, 1, changed && difference == "member" ? "newns.test." : Fixture.Ns));
                if (changed && difference == "address" && q.Type == DnsRecordType.AAAA) return Fixture.Answers(Fixture.Address(q.Name, "2606:4700::1"));
                return null;
            }
        };
        var result = await f.Run();
        Assert.Equal(DnsReadinessOutcome.Ready, result.Outcome);
        Assert.Equal(1, result.TopologyRestarts);
        Assert.Equal(2, result.CompletedRounds);
        Assert.Equal(1, f.Eligible);
    }

    [Fact]
    public async Task FifthTopologyChangeStops()
    {
        int n = 0;
        var f = new Fixture { Respond = q => q.Type == DnsRecordType.A ? Fixture.Answers(Fixture.Address(q.Name, $"9.9.9.{++n}")) : null };
        var result = await f.Run();
        Assert.Equal(DnsReadinessReason.TopologyChangeLimit, result.Reason);
        Assert.Equal(4, result.TopologyRestarts);
        Assert.Equal(0, f.Eligible);
    }
}
