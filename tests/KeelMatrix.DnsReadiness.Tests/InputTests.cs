using System.Net;
using Xunit;

namespace KeelMatrix.DnsReadiness.Tests;

public class InputTests
{
    [Theory]
    [InlineData("")]
    [InlineData("_acme-challenge..test")]
    [InlineData("_acme-challenge.example..")]
    [InlineData("_acme-challenge.-leading.test")]
    [InlineData("_ACME-CHALLENGE.a.trailing-.")]
    [InlineData("_acme-challenge.a.-both-.test.")]
    [InlineData("_acme-challenge.-")]
    [InlineData("foo._acme-challenge.test")]
    [InlineData("_acme-challenge.*.test")]
    [InlineData("_acme-challenge.é.test")]
    [InlineData("_acme-challenge.a\\.test")]
    [InlineData("_acme-challenge.a b")]
    [InlineData("_acme-challenge.a\ntest")]
    [InlineData("127.0.0.1")]
    public void InvalidNamesSendNothing(string name)
    {
        var fixture = new Fixture();
        Assert.Throws<ArgumentException>("challengeOwner", () => { _ = fixture.Checker().WaitAsync(name, Fixture.Value); });
        Assert.Empty(fixture.Requests);
    }

    [Fact]
    public async Task NameAndTokenBoundaries()
    {
        var f = new Fixture();
        string name = "_acme-challenge." + string.Join(".", new string('b', 63), new string('c', 63), new string('d', 63), new string('e', 45));
        Assert.Equal(253, name.Length);
        Assert.Equal(name + ".", DnsNames.Owner(name.ToUpperInvariant() + "."));
        Assert.Throws<ArgumentException>(() => DnsNames.Owner(name + "e"));
        Assert.Throws<ArgumentException>(() => DnsNames.Owner("_acme-challenge." + new string('a', 64)));
        Assert.Throws<ArgumentException>(() => DnsNames.Owner("_acme-challenge.-" + new string('a', 62)));
        Assert.Throws<ArgumentException>(() => DnsNames.Owner("_acme-challenge." + new string('a', 62) + "-."));
        Assert.Equal("_acme-challenge.a.", DnsNames.Owner("_ACME-CHALLENGE.a"));
        foreach (var value in new[] { new string('a', 42), new string('a', 44), new string('a', 42) + "=", new string('a', 42) + " ", new string('a', 42) + "é" })
            Assert.Throws<ArgumentException>("expectedValue", () => { _ = f.Checker().WaitAsync(Fixture.Owner, value); });
        Assert.Empty(f.Requests);
        Assert.Equal(DnsReadinessOutcome.Ready, (await f.Checker().WaitAsync(Fixture.Owner.ToUpperInvariant(), Fixture.Value)).Outcome);
    }

    [Fact]
    public async Task OptionsSnapshotIncludesMutableEndpointAndAddressList()
    {
        var f = new Fixture();
        var endpoint = new IPEndPoint(IPAddress.Loopback, 9999);
        var addresses = new[] { IPAddress.Loopback };
        var options = new DnsReadinessOptions(endpoint) { AllowedNonPublicAuthoritativeAddresses = addresses };
        var checker = f.Checker(options);
        endpoint.Port = 1;
        options.BootstrapResolver.Port = 1;
        addresses[0] = IPAddress.Parse("10.0.0.1");
        f.Respond = q => q.Type == DnsClientX.DnsRecordType.A ? Fixture.Answers(Fixture.Address(q.Name, "127.0.0.1")) : null;
        var result = await checker.WaitAsync(Fixture.Owner, Fixture.Value);
        Assert.Equal(DnsReadinessOutcome.Ready, result.Outcome);
        Assert.All(f.Requests, q => Assert.Equal(q.Recursive ? 9999 : 53, q.Endpoint.Port));
        Assert.Throws<NotSupportedException>(() => ((IList<string>)result.CnameChain).Clear());
    }

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("::")]
    [InlineData("255.255.255.255")]
    [InlineData("224.0.0.1")]
    [InlineData("ff02::1")]
    [InlineData("fe80::1%2")]
    [InlineData("::ffff:224.0.0.1")]
    public void AbsoluteDenialsAlsoApplyToExplicitConfiguration(string value)
    {
        var address = IPAddress.Parse(value);
        Assert.ThrowsAny<ArgumentException>(() => new DnsReadinessOptions(new IPEndPoint(address, 53)));
        var f = new Fixture(); var o = f.Options();
        o.AllowedNonPublicAuthoritativeAddresses = new[] { address };
        Assert.ThrowsAny<ArgumentException>(() => f.Checker(o));
    }

    [Theory]
    [InlineData(999, true)]
    [InlineData(1000, true)]
    [InlineData(1001, false)]
    [InlineData(2000, false)]
    public void QueryTimeoutMustFitOverallTimeout(int milliseconds, bool valid)
    {
        var f = new Fixture();
        var o = f.Options();
        o.QueryTimeout = TimeSpan.FromMilliseconds(milliseconds);
        if (valid) f.Checker(o);
        else Assert.Contains("Timeout", Assert.Throws<ArgumentOutOfRangeException>("QueryTimeout", () => f.Checker(o)).Message);
        Assert.Empty(f.Requests);
    }

    [Fact]
    public void ShortOverallTimeoutRequiresACompatibleQueryTimeout()
    {
        var options = new DnsReadinessOptions(Fixture.Bootstrap) { Timeout = TimeSpan.FromSeconds(1) };
        var error = Assert.Throws<ArgumentOutOfRangeException>("QueryTimeout", () => new DnsReadinessChecker(options));
        Assert.Contains("less than or equal to Timeout", error.Message);
    }

    [Fact]
    public void TimingAndExceptionBounds()
    {
        var f = new Fixture();
        foreach (var change in new Action<DnsReadinessOptions>[] {
            o => o.Timeout = TimeSpan.FromMilliseconds(999), o => o.Timeout = TimeSpan.FromMinutes(31),
            o => o.QueryTimeout = TimeSpan.FromMilliseconds(99), o => o.QueryTimeout = TimeSpan.FromSeconds(11),
            o => o.QueryTimeout = TimeSpan.FromSeconds(2), o => o.PollInterval = TimeSpan.FromMilliseconds(249),
            o => o.PollInterval = TimeSpan.FromSeconds(31),
            o => o.AllowedNonPublicAuthoritativeAddresses = Enumerable.Repeat(IPAddress.Loopback,17).ToArray()
        }) { var o = f.Options(); change(o); Assert.ThrowsAny<ArgumentException>(() => f.Checker(o)); }
        Assert.ThrowsAny<ArgumentException>(() => new DnsReadinessOptions(new IPEndPoint(IPAddress.Loopback, 0)));
    }
}
