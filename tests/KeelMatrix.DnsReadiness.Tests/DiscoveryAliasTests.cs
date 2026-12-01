using DnsClientX;
using Xunit;

namespace KeelMatrix.DnsReadiness.Tests;

public class DiscoveryAliasTests
{
    public static IEnumerable<object[]> AnswerSets()
    {
        foreach (var phase in new[] { DnsRecordType.CNAME, DnsRecordType.SOA, DnsRecordType.NS, DnsRecordType.A, DnsRecordType.AAAA })
            foreach (bool final in new[] { false, true })
                foreach (int code in new[] { 0, 3 })
                    foreach (string shape in new[] { "conflict", "duplicate", "foreign", "other-class", "invalid-first", "invalid-last" })
                        yield return new object[] { phase, final, code, shape };
    }

    [Theory, MemberData(nameof(AnswerSets))]
    public async Task AliasSetInterpretedBeforePhaseDispatch(DnsRecordType phase, bool final, int code, string shape)
    {
        const string target = "alias.example.test.";
        int attempt = 0, selections = 0;
        var f = new Fixture
        {
            Respond = q =>
            {
                if (q.Type == DnsRecordType.CNAME && q.Name == Fixture.Owner) attempt++;
                if (q.Type != phase || (final && attempt == 1) || (phase == DnsRecordType.CNAME && q.Name != Fixture.Owner)) return null;
                selections++;
                var first = new Record(q.Name, DnsRecordType.CNAME, 1, target);
                var second = new Record(shape == "foreign" ? "foreign.test." : q.Name, DnsRecordType.CNAME,
                    (ushort)(shape == "other-class" ? 3 : 1), shape == "duplicate" ? target.ToUpperInvariant().TrimEnd('.') : "other.test.");
                var invalid = new Record(q.Name, DnsRecordType.CNAME, 1, "bad-.test.");
                return new Reply
                {
                    Code = code,
                    Answers = shape switch
                    {
                        "invalid-first" => new[] { invalid, first, second },
                        "invalid-last" => new[] { first, second, invalid },
                        _ => new[] { first, second }
                    }
                };
            }
        };
        var result = await f.Run();
        var reason = shape.StartsWith("invalid", StringComparison.Ordinal) ? DnsReadinessReason.UnsupportedName :
            phase is DnsRecordType.A or DnsRecordType.AAAA ? DnsReadinessReason.UnsupportedAlias :
            shape == "conflict" ? DnsReadinessReason.ConflictingCname :
            phase == DnsRecordType.CNAME ? DnsReadinessReason.None : DnsReadinessReason.DiscoveryUnavailable;
        Assert.Equal(reason, result.Reason);
        if (reason is DnsReadinessReason.None)
        {
            Assert.Equal(DnsReadinessOutcome.Ready, result.Outcome);
            Assert.Equal(new[] { Fixture.Owner, target }, result.CnameChain);
        }
        else if (reason is DnsReadinessReason.DiscoveryUnavailable)
        {
            Assert.Equal(DnsReadinessOutcome.TimedOut, result.Outcome);
            Assert.True(selections > 1);
            // SOA is queried first at the challenge owner. NS is queried at its ancestor zone.
            Assert.Equal(phase == DnsRecordType.SOA ? new[] { Fixture.Owner, target } : new[] { Fixture.Owner }, result.CnameChain);
            Assert.Equal(final ? Fixture.Owner : null, result.TargetOwner);
            Assert.Equal(final ? Fixture.Zone : null, result.Zone);
            Assert.Equal(final ? 1 : 0, result.CompletedRounds);
            bool retained = final && phase == DnsRecordType.NS;
            Assert.Equal(retained, result.ObservationStartedAtUtc.HasValue);
            Assert.Equal(retained, result.ObservationCompletedAtUtc.HasValue);
            if (retained) Assert.Equal(DnsAuthorityStatus.Matched, Assert.Single(Assert.Single(result.Nameservers).Endpoints).Status);
            else Assert.Empty(result.Nameservers);
        }
        else
        {
            Assert.Equal(DnsReadinessOutcome.InvalidDiscovery, result.Outcome);
            Assert.Equal(1, selections);
            Assert.Equal(phase, f.Requests.Last().Type);
            Assert.Equal(final ? 1 : 0, f.Requests.Count(q => !q.Recursive));
        }
        Assert.DoesNotContain(f.Requests, q => q.Name is "other.test." or "bad-.test.");
    }

    [Theory]
    [InlineData(DnsRecordType.A)]
    [InlineData(DnsRecordType.AAAA)]
    public async Task AddressAliasCannotExtendChainEvenWhenMemberIsTheTail(DnsRecordType phase)
    {
        const string tail = "both.example.test.";
        var f = new Fixture
        {
            Respond = q => q.Type switch
            {
                DnsRecordType.CNAME when q.Name == Fixture.Owner => Fixture.Answers(new Record(q.Name, q.Type, 1, tail)),
                DnsRecordType.NS => Fixture.Answers(new Record(q.Name, q.Type, 1, tail)),
                _ when q.Type == phase => Fixture.Answers(new Record(q.Name, DnsRecordType.CNAME, 1, "other.test.")),
                _ => null
            }
        };
        var result = await f.Run();
        Assert.Equal(DnsReadinessReason.UnsupportedAlias, result.Reason);
        Assert.Equal(new[] { Fixture.Owner, tail }, result.CnameChain);
        Assert.Equal((tail, phase), (f.Requests.Last().Name, f.Requests.Last().Type));
        Assert.DoesNotContain(f.Requests, q => !q.Recursive || q.Name == "other.test.");
    }
}
