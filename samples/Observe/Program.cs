using System.Globalization;
using System.Net;
using KeelMatrix.DnsReadiness;

Environment.SetEnvironmentVariable("KEELMATRIX_NO_TELEMETRY", "1");
bool localAuthority = args.Length == 5 && args[4] == "--allow-loopback-authority";
if ((!localAuthority && args.Length != 4) || !IPAddress.TryParse(args[0], out var address) ||
    (localAuthority && !IPAddress.IsLoopback(address)) ||
    !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535)
{
    Console.Error.WriteLine("Usage: Observe <bootstrap-ip> <port> <challenge-owner> <expected-dns01-value> [--allow-loopback-authority]");
    return 2;
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
try
{
    var options = new DnsReadinessOptions(new IPEndPoint(address, port));
    if (localAuthority) options.AllowedNonPublicAuthoritativeAddresses = new[] { IPAddress.Loopback };
    var checker = new DnsReadinessChecker(options);
    var result = await checker.WaitAsync(args[2], args[3], stop.Token);
    Console.WriteLine($"{result.Outcome} ({result.Reason})");
    foreach (var ns in result.Nameservers) Console.WriteLine($"{ns.Name} {ns.Status}");
    return result.Outcome == DnsReadinessOutcome.Ready ? 0 : 1;
}
catch (ArgumentException e) { Console.Error.WriteLine(e.Message); return 2; }
catch (OperationCanceledException) { return 130; }
