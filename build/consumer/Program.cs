using System;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using KeelMatrix.DnsReadiness;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args.Length == 3)
        {
            // Disposable local zone used by the staging integration.
            var options = new DnsReadinessOptions(new IPEndPoint(IPAddress.Loopback, 53))
            {
                Timeout = TimeSpan.FromSeconds(1),
                QueryTimeout = TimeSpan.FromMilliseconds(300),
                PollInterval = TimeSpan.FromMilliseconds(250),
                AllowedNonPublicAuthoritativeAddresses = new[] { IPAddress.Loopback }
            };
            var result = await new DnsReadinessChecker(options).WaitAsync(args[0], args[1]);
            Console.WriteLine($"{result.Outcome} {result.Reason} ({result.LogicalQueries} queries)");
            return result.Outcome.ToString() == args[2] ? 0 : 1;
        }

        var asset = typeof(DnsReadinessChecker).Assembly.GetCustomAttribute<TargetFrameworkAttribute>()!.FrameworkName;
        var assembly = typeof(DnsReadinessChecker).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        if (args.Length != 2 || asset != args[0] || version != "0.1.0+" + args[1] ||
            assembly.GetName().Version!.ToString() != "0.1.0.0")
            throw new InvalidOperationException($"Unexpected library: {asset} {version}");
        using var peer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var registration = timeout.Token.Register(peer.Close);
        var checker = new DnsReadinessChecker(new DnsReadinessOptions((IPEndPoint)peer.Client.LocalEndPoint!));
        string value = new string('a', 43);
        foreach (var owner in new[] { "_acme-challenge.-leading.test", "_acme-challenge.example.trailing-." })
        {
            try { _ = checker.WaitAsync(owner, value, timeout.Token); }
            catch (ArgumentException) { continue; }
            throw new InvalidOperationException($"Accepted invalid owner {owner}");
        }

        const string validOwner = "_acme-challenge.dns-01.test.";
        var cycle = checker.WaitAsync(validOwner, value, timeout.Token);
        await AnswerAsync(peer, 5, new byte[] { 0xc0, 12 }); // CNAME back to the question
        CheckResult(await cycle, DnsReadinessReason.CnameCycle, 1);

        var alias = checker.WaitAsync(validOwner, value, timeout.Token);
        await AnswerAsync(peer, 5, Encoding.ASCII.GetBytes("\u0004-bad\0"));
        CheckResult(await alias, DnsReadinessReason.UnsupportedName, 1);

        var ns = checker.WaitAsync(validOwner, value, timeout.Token);
        await AnswerAsync(peer, 5, null); // No CNAME
        await AnswerAsync(peer, 6, new byte[22]); // Exact-owner SOA with root MNAME and RNAME
        await AnswerAsync(peer, 2, Encoding.ASCII.GetBytes("\u0004bad-\0"));
        CheckResult(await ns, DnsReadinessReason.UnsupportedName, 3);
        Console.WriteLine($"{asset} passed caller, CNAME and nameserver label checks.");
        return 0;
    }

    private static async Task AnswerAsync(UdpClient peer, byte type, byte[]? data)
    {
        var incoming = await peer.ReceiveAsync();
        var query = incoming.Buffer;
        if (query[query.Length - 4] != 0 || query[query.Length - 3] != type)
            throw new InvalidOperationException($"Expected a question of type {type}");
        byte[] reply = new byte[query.Length + (data == null ? 0 : 12 + data.Length)];
        query.CopyTo(reply, 0);
        reply[2] = 0x85;
        if (data != null)
        {
            reply[7] = 1;
            byte[] header = { 0xc0, 12, 0, type, 0, 1, 0, 0, 0, 1, 0, checked((byte)data.Length) };
            header.CopyTo(reply, query.Length);
            data.CopyTo(reply, query.Length + header.Length);
        }
        await peer.SendAsync(reply, reply.Length, incoming.RemoteEndPoint);
    }

    private static void CheckResult(DnsReadinessResult result, DnsReadinessReason reason, int queries)
    {
        if (result.Outcome != DnsReadinessOutcome.InvalidDiscovery || result.Reason != reason || result.LogicalQueries != queries)
            throw new InvalidOperationException($"Expected InvalidDiscovery/{reason} after {queries} queries, got {result.Outcome}/{result.Reason} after {result.LogicalQueries}");
    }
}
