using System;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Versioning;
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
        var run = checker.WaitAsync("_acme-challenge.example.test.", new string('a', 43), timeout.Token);
        var incoming = await peer.ReceiveAsync();
        var query = incoming.Buffer;
        // A well-formed CNAME which points back to the question name.
        byte[] answer = { 0xc0, 12, 0, 5, 0, 1, 0, 0, 0, 1, 0, 2, 0xc0, 12 };
        byte[] reply = new byte[query.Length + answer.Length];
        query.CopyTo(reply, 0);
        reply[2] = 0x85;
        reply[7] = 1;
        answer.CopyTo(reply, query.Length);
        await peer.SendAsync(reply, reply.Length, incoming.RemoteEndPoint);
        var evidence = await run;
        Console.WriteLine($"{asset} {evidence.Outcome} {evidence.Reason} ({evidence.LogicalQueries} query)");
        return evidence.Reason == DnsReadinessReason.CnameCycle && evidence.LogicalQueries == 1 ? 0 : 1;
    }
}
