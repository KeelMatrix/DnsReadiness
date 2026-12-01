using DnsClientX;
using Xunit;

namespace KeelMatrix.DnsReadiness.Tests;

public class ObservationTests
{
    [Theory]
    [InlineData("split", DnsAuthorityStatus.Matched)]
    [InlineData("different", DnsAuthorityStatus.MissingValue)]
    [InlineData("separate", DnsAuthorityStatus.MissingValue)]
    [InlineData("owner", DnsAuthorityStatus.MissingValue)]
    [InlineData("class", DnsAuthorityStatus.MissingValue)]
    [InlineData("aa", DnsAuthorityStatus.NotAuthoritative)]
    [InlineData("empty", DnsAuthorityStatus.MissingValue)]
    [InlineData("nx", DnsAuthorityStatus.NameError)]
    [InlineData("refused", DnsAuthorityStatus.Refused)]
    [InlineData("servfail", DnsAuthorityStatus.ServerFailure)]
    [InlineData("truncated", DnsAuthorityStatus.InvalidResponse)]
    [InlineData("shortFrame", DnsAuthorityStatus.InvalidResponse)]
    public async Task FirstRespondingRouteDecidesNameserver(string variant, DnsAuthorityStatus expected)
    {
        var f = new Fixture
        {
            Respond = q =>
            {
                if (q.Type == DnsRecordType.A) return Fixture.Answers(Fixture.Address(q.Name, "9.9.9.10"), Fixture.Address(q.Name, "9.9.9.2"));
                if (q.Type != DnsRecordType.TXT || q.Endpoint.Address.ToString() == "9.9.9.10") return null;
                var good = Fixture.Txt(q.Name, Fixture.Value);
                return variant switch
                {
                    "shortFrame" => throw new EndOfStreamException(),
                    "split" => Fixture.Answers(Fixture.Txt(q.Name, Fixture.Value[..20], "", Fixture.Value[20..])),
                    "different" => Fixture.Answers(Fixture.Txt(q.Name, Fixture.Value.ToLowerInvariant())),
                    "separate" => Fixture.Answers(Fixture.Txt(q.Name, Fixture.Value[..20]), Fixture.Txt(q.Name, Fixture.Value[20..])),
                    "owner" => Fixture.Answers(Fixture.Txt("other.test.", Fixture.Value)),
                    "class" => Fixture.Answers(new Record(q.Name, q.Type, 3, "", good.Bytes)),
                    "aa" => new Reply { Answers = new[] { good } },
                    "nx" => new Reply { Code = 3 },
                    "refused" => new Reply { Code = 5 },
                    "servfail" => new Reply { Code = 2 },
                    "truncated" => new Reply { Truncated = true },
                    _ => Fixture.Answers()
                };
            }
        };
        var result = await f.Run();
        var server = Assert.Single(result.Nameservers);
        Assert.Equal(expected, server.Status);
        Assert.Equal(expected == DnsAuthorityStatus.Matched ? DnsReadinessOutcome.Ready : DnsReadinessOutcome.TimedOut, result.Outcome);
        Assert.Equal("9.9.9.2", server.Endpoints[0].Address);
        Assert.Equal(DnsAuthorityStatus.NotAttempted, server.Endpoints[1].Status);
        Assert.DoesNotContain(f.Requests, q => !q.Recursive && q.Endpoint.Address.ToString() == "9.9.9.10");
        Assert.Equal(expected == DnsAuthorityStatus.Matched ? 1 : 0, f.Eligible);
    }

    [Fact]
    public async Task UnreachableAdvancesOnlyWithinOneNameserver()
    {
        var f = new Fixture
        {
            Respond = q => q.Type switch
            {
                DnsRecordType.NS => Fixture.Answers(new Record(q.Name, q.Type, 1, "ns-a.test."), new Record(q.Name, q.Type, 1, "ns-b.test.")),
                DnsRecordType.A when q.Name == "ns-a.test." => Fixture.Answers(Fixture.Address(q.Name, "8.8.8.1"), Fixture.Address(q.Name, "8.8.8.2")),
                DnsRecordType.TXT when q.Endpoint.Address.ToString() != "8.8.8.2" => throw new TimeoutException(),
                _ => null
            }
        };
        var result = await f.Run();
        Assert.Equal(DnsReadinessOutcome.TimedOut, result.Outcome);
        Assert.Equal(new[] { DnsAuthorityStatus.Unreachable, DnsAuthorityStatus.Matched }, result.Nameservers[0].Endpoints.Select(e => e.Status));
        Assert.Equal(DnsAuthorityStatus.Unreachable, result.Nameservers[1].Status);
    }

    [Fact]
    public async Task TimeoutIncludesTcpFallbackAndConfirmation()
    {
        var f = new Fixture();
        f.Respond = q =>
        {
            if (q.Type != DnsRecordType.TXT) return null;
            f.Advance(TimeSpan.FromMilliseconds(q.Transport == DnsTransport.Udp ? 600 : 350));
            return q.Transport == DnsTransport.Udp ? new Reply { Truncated = true } : null;
        };
        var result = await f.Run();
        Assert.Equal(DnsReadinessOutcome.TimedOut, result.Outcome);
        Assert.Equal(DnsAuthorityStatus.Unreachable, result.Nameservers.Single().Status);
        Assert.Equal(2, f.Requests.Count(q => !q.Recursive));
    }
}
