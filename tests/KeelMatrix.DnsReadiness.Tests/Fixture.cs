using System.Collections.Concurrent;
using System.Net;
using System.Text;
using DnsClientX;

namespace KeelMatrix.DnsReadiness.Tests;

internal sealed record Request(IPEndPoint Endpoint, string Name, DnsRecordType Type, bool Recursive, DnsTransport Transport);

internal sealed class Fixture : IDnsWire, IClock
{
    internal const string Owner = "_acme-challenge.example.test.";
    internal static readonly string Value = new('A', 43);
    internal const string Zone = "example.test.";
    internal const string Ns = "ns1.example.test.";
    internal static readonly IPEndPoint Bootstrap = new(IPAddress.Loopback, 5353);
    internal Func<Request, Reply?>? Respond { get; set; }
    internal Func<Request, CancellationToken, Task>? Before { get; set; }
    internal ConcurrentQueue<Request> Requests { get; } = new();
    internal int Eligible;
    internal async Task AssertSignals(int count)
    {
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        while (Volatile.Read(ref Eligible) < count) await Task.Delay(5, guard.Token);
        Xunit.Assert.Equal(count, Volatile.Read(ref Eligible));
    }

    private long ticks;
    private int active, peak;
    public int Peak => peak;
    internal Action? OnTimeRead { get; set; }
    public TimeSpan Now { get { OnTimeRead?.Invoke(); return TimeSpan.FromTicks(Interlocked.Read(ref ticks)); } }
    internal Action? OnUtcRead { get; set; }
    public DateTimeOffset UtcNow { get { OnUtcRead?.Invoke(); return DateTimeOffset.UnixEpoch + Now; } }
    public void Advance(TimeSpan by) => Interlocked.Add(ref ticks, by.Ticks);
    public Task Delay(TimeSpan delay, CancellationToken token) { token.ThrowIfCancellationRequested(); Advance(delay); return Task.CompletedTask; }

    internal DnsReadinessOptions Options() => new(Bootstrap)
    { Timeout = TimeSpan.FromSeconds(1), QueryTimeout = TimeSpan.FromMilliseconds(900), PollInterval = TimeSpan.FromMilliseconds(250) };

    internal DnsReadinessChecker Checker(DnsReadinessOptions? options = null, Action? signal = null) =>
        new(options ?? Options(), this, this, signal ?? (() => Interlocked.Increment(ref Eligible)));

    internal Task<DnsReadinessResult> Run() => Checker().WaitAsync(Owner, Value);

    public async Task<Reply> SendAsync(IPEndPoint endpoint, string owner, DnsRecordType type, bool recursive, DnsTransport transport,
        int timeoutMilliseconds, CancellationToken token)
    {
        var request = new Request(endpoint, owner, type, recursive, transport);
        Requests.Enqueue(request);
        int concurrent = Interlocked.Increment(ref active);
        int previous;
        do { previous = peak; } while (previous < concurrent && Interlocked.CompareExchange(ref peak, concurrent, previous) != previous);
        try
        {
            if (Before != null) await Before(request, token);
            return Respond?.Invoke(request) ?? Default(request);
        }
        finally { Interlocked.Decrement(ref active); }
    }

    internal static Reply Default(Request request) => request.Type switch
    {
        DnsRecordType.SOA when request.Name == Zone => Answers(new Record(Zone, request.Type, 1, "")),
        DnsRecordType.NS => Answers(new Record(Zone, request.Type, 1, Ns)),
        DnsRecordType.A => Answers(Address(request.Name, "8.8.8.8")),
        DnsRecordType.TXT => Answers(Txt(request.Name, Value)),
        _ => Answers()
    };

    internal static Reply Answers(params Record[] records) => new() { Answers = records, Authoritative = true, Count = records.Length };
    internal static Record Address(string name, string address)
    {
        var bytes = IPAddress.Parse(address).GetAddressBytes();
        return new Record(name, bytes.Length == 4 ? DnsRecordType.A : DnsRecordType.AAAA, 1, address, bytes);
    }
    internal static Record Txt(string name, params string[] segments) => new(name, DnsRecordType.TXT, 1, "",
        segments.SelectMany(s => new[] { (byte)s.Length }.Concat(Encoding.ASCII.GetBytes(s))).ToArray());
}
