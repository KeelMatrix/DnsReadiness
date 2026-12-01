using System.Net;
using DnsClientX;
using Xunit;

namespace KeelMatrix.DnsReadiness.Tests;

public class DestinationTests
{
    public static TheoryData<string, string> DeniedRanges => new() {
        {"0.0.0.0","0.255.255.255"},{"10.0.0.0","10.255.255.255"},{"100.64.0.0","100.127.255.255"},
        {"127.0.0.0","127.255.255.255"},{"169.254.0.0","169.254.255.255"},{"172.16.0.0","172.31.255.255"},
        {"192.0.0.0","192.0.0.255"},{"192.0.2.0","192.0.2.255"},{"192.88.99.0","192.88.99.255"},
        {"192.168.0.0","192.168.255.255"},{"198.18.0.0","198.19.255.255"},{"198.51.100.0","198.51.100.255"},
        {"203.0.113.0","203.0.113.255"},{"224.0.0.0","239.255.255.255"},{"240.0.0.0","255.255.255.255"},
        {"::","1fff:ffff:ffff:ffff:ffff:ffff:ffff:ffff"},{"4000::","ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff"},
        {"2001::","2001:1ff:ffff:ffff:ffff:ffff:ffff:ffff"},{"2001:db8::","2001:db8:ffff:ffff:ffff:ffff:ffff:ffff"},
        {"2002::","2002:ffff:ffff:ffff:ffff:ffff:ffff:ffff"},{"3fff::","3fff:fff:ffff:ffff:ffff:ffff:ffff:ffff"} };

    [Theory, MemberData(nameof(DeniedRanges))]
    public void BothEndsOfEveryDeniedRangeAreBlocked(string first, string last)
    {
        foreach (var text in new[] { first, last }) Assert.False(Destinations.Public(IPAddress.Parse(text)));
    }

    [Theory]
    [InlineData("100.63.255.255")]
    [InlineData("100.128.0.0")]
    [InlineData("172.15.255.255")]
    [InlineData("172.32.0.0")]
    [InlineData("192.0.1.0")]
    [InlineData("198.20.0.0")]
    [InlineData("2000::")]
    [InlineData("2001:200::")]
    [InlineData("3fff:1000::")]
    public void AdjacentPublicUnicastIsAdmitted(string text) => Assert.True(Destinations.Public(IPAddress.Parse(text)));

    public static IEnumerable<object[]> PartialCases()
    {
        foreach (bool ipv6 in new[] { false, true })
            foreach (bool failed in new[] { false, true })
                foreach (bool allowed in new[] { false, true })
                    foreach (bool final in new[] { false, true })
                        yield return new object[] { ipv6, failed, allowed, final };
    }

    [Theory, MemberData(nameof(PartialCases))]
    public async Task AddressPolicyAppliesAcrossFailedAndEmptyFamilies(bool ipv6, bool failed, bool allowed, bool final)
    {
        string address = ipv6 ? "::1" : "127.0.0.1";
        int generation = 0;
        var f = new Fixture
        {
            Respond = q =>
        {
            if (q.Type == DnsRecordType.CNAME) generation++;
            if (final && generation == 1) return null;
            if (q.Type == (ipv6 ? DnsRecordType.AAAA : DnsRecordType.A)) return Fixture.Answers(Fixture.Address(q.Name, address));
            if (q.Type == (ipv6 ? DnsRecordType.A : DnsRecordType.AAAA)) return new Reply { Code = failed ? 2 : 0 };
            return null;
        }
        };
        var options = f.Options();
        if (allowed) options.AllowedNonPublicAuthoritativeAddresses = new[] { IPAddress.Parse(address) };
        var result = await f.Checker(options).WaitAsync(Fixture.Owner, Fixture.Value);
        Assert.Equal(!allowed ? DnsReadinessReason.DestinationPolicy : failed ? DnsReadinessReason.DiscoveryUnavailable : DnsReadinessReason.None, result.Reason);
        if (!allowed)
        {
            var endpoint = Assert.Single(Assert.Single(result.Nameservers).Endpoints);
            Assert.Equal((address, DnsAuthorityStatus.NotAttempted), (endpoint.Address, endpoint.Status));
            Assert.DoesNotContain(f.Requests, q => !q.Recursive && q.Endpoint.Address.ToString() == address);
        }
    }

    [Theory]
    [InlineData("a.test.")]
    [InlineData("z.test.")]
    public async Task BlockedAcrossNameserversWinsOverIncompleteResolution(string blockedNs)
    {
        var f = new Fixture
        {
            Respond = q => q.Type switch
        {
            DnsRecordType.NS => Fixture.Answers(new Record(q.Name, q.Type, 1, "a.test."), new Record(q.Name, q.Type, 1, "z.test.")),
            DnsRecordType.A when q.Name == blockedNs => Fixture.Answers(Fixture.Address(q.Name, "127.0.0.1")),
            DnsRecordType.AAAA when q.Name != blockedNs => new Reply { Code = 2 },
            _ => null
        }
        };
        var result = await f.Run();
        Assert.Equal(DnsReadinessReason.DestinationPolicy, result.Reason);
        Assert.Equal("127.0.0.1", Assert.Single(result.Nameservers.Single(ns => ns.Name == blockedNs).Endpoints).Address);
        Assert.All(f.Requests, q => Assert.True(q.Recursive));
    }

    [Fact]
    public async Task OneProhibitedAddressPreventsEveryDirectSend()
    {
        var f = new Fixture
        {
            Respond = q => q.Type == DnsRecordType.AAAA ?
            Fixture.Answers(Fixture.Address(q.Name, "::ffff:127.0.0.1")) : null
        };
        var result = await f.Run();
        Assert.Equal(DnsReadinessOutcome.DestinationBlocked, result.Outcome);
        Assert.All(f.Requests, q => Assert.True(q.Recursive));
        Assert.Equal(new[] { "8.8.8.8", "127.0.0.1" }, result.Nameservers.Single().Endpoints.Select(e => e.Address));
        Assert.All(result.Nameservers.Single().Endpoints, e => { Assert.Null(e.Transport); Assert.Null(e.ObservedAtUtc); });
    }
}
