using System.Globalization;
using System.Net;
using KeelMatrix.DnsReadiness;

if (args.Length != 4 || !IPAddress.TryParse(args[0], out var address) ||
    !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535)
{
    Console.Error.WriteLine("Usage: Observe <bootstrap-ip> <port> <challenge-owner> <expected-dns01-value>");
    return 2;
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
try
{
    var checker = new DnsReadinessChecker(new DnsReadinessOptions(new IPEndPoint(address, port)));
    var result = await checker.WaitAsync(args[2], args[3], stop.Token);
    Console.WriteLine($"{result.Outcome} ({result.Reason})");
    foreach (var ns in result.Nameservers) Console.WriteLine($"{ns.Name} {ns.Status}");
    return result.Outcome == DnsReadinessOutcome.Ready ? 0 : 1;
}
catch (ArgumentException e) { Console.Error.WriteLine(e.Message); return 2; }
catch (OperationCanceledException) { return 130; }
