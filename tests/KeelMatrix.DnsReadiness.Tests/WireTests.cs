using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using DnsClientX;
using Xunit;

namespace KeelMatrix.DnsReadiness.Tests;

public class WireTests
{
    private readonly Xunit.Abstractions.ITestOutputHelper output;
    public WireTests(Xunit.Abstractions.ITestOutputHelper output) => this.output = output;
    private static readonly DnsWire Wire = new();

    [Fact]
    public async Task UdpPreservesAuthoritativeOwnerClassAndSegmentBytes()
    {
        using var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var endpoint = (IPEndPoint)socket.Client.LocalEndPoint!;
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var exchange = Wire.SendAsync(endpoint, Fixture.Owner, DnsRecordType.TXT, false, DnsTransport.Udp, 2000, guard.Token);
        var request = await socket.ReceiveAsync(guard.Token);
        Assert.Equal(0, request.Buffer[2] & 1);
        byte[] bytes = Response(request.Buffer, Encoding.ASCII.GetBytes("\u0003abc\u0002XY"));
        await socket.SendAsync(bytes, request.RemoteEndPoint, guard.Token);
        var reply = await exchange;
        Assert.True(reply.Authoritative);
        var rr = Assert.Single(reply.Answers);
        Assert.True(rr.Is(Fixture.Owner, DnsRecordType.TXT), $"Owner '{rr.Owner}', class {rr.Class}");
        Assert.True(DnsNames.MatchesTxt(rr.Bytes, "abcXY"));
    }

    [Theory]
    [InlineData("id")]
    [InlineData("question")]
    [InlineData("counts")]
    [InlineData("rdata")]
    [InlineData("forward")]
    [InlineData("self")]
    public async Task InvalidReplyCannotBecomeEvidence(string fault)
    {
        using var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var query = Wire.SendAsync((IPEndPoint)socket.Client.LocalEndPoint!, Fixture.Owner, DnsRecordType.TXT, false, DnsTransport.Udp, 2000, guard.Token);
        var request = await socket.ReceiveAsync(guard.Token);
        var packet = Response(request.Buffer, new byte[] { 1, 65 });
        switch (fault)
        {
            case "id": packet[0] ^= 1; break;
            case "question": packet[13] = (byte)'z'; break;
            case "counts": packet[6] = 255; break;
            case "rdata": Array.Resize(ref packet, packet.Length - 1); break;
            case "forward": packet[request.Buffer.Length + 1] = (byte)(request.Buffer.Length + 2); break;
            case "self": packet[request.Buffer.Length + 1] = (byte)request.Buffer.Length; break;
        }
        await socket.SendAsync(packet, request.RemoteEndPoint, guard.Token);
        await Assert.ThrowsAsync<DnsClientException>(() => query);
    }

    [Fact]
    public async Task TruncatedUdpUsesTcpAtSameBootstrapAndCorrelatesTheReply()
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var endpoint = (IPEndPoint)udp.Client.LocalEndPoint!;
        using var tcp = new TcpListener(endpoint);
        tcp.Start();
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var checker = new DnsReadinessChecker(new DnsReadinessOptions(endpoint));
        var run = checker.WaitAsync(Fixture.Owner, Fixture.Value, guard.Token);
        var first = await udp.ReceiveAsync(guard.Token);
        var truncated = first.Buffer.ToArray();
        truncated[2] |= 0x82;
        await udp.SendAsync(truncated, first.RemoteEndPoint, guard.Token);
        using var peer = await tcp.AcceptTcpClientAsync(guard.Token);
        var stream = peer.GetStream();
        var second = await ReadFrame(stream, guard.Token);
        Assert.Equal(first.Buffer[2..], second[2..]);
        var packet = Response(second, new byte[] { 0xc0, 12 }, 5);
        await stream.WriteAsync(new byte[] { 0, (byte)packet.Length }.Concat(packet).ToArray(), guard.Token);
        var evidence = await run;
        Assert.Equal(DnsReadinessReason.CnameCycle, evidence.Reason);
        Assert.Equal(1, evidence.LogicalQueries);
        await AssertClosed(stream, guard.Token);
    }

    [Fact]
    public async Task AuthoritySectionSoaIsNotAnExactZoneAnswer()
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var checker = new DnsReadinessChecker(new DnsReadinessOptions((IPEndPoint)udp.Client.LocalEndPoint!));
        var run = checker.WaitAsync(Fixture.Owner, Fixture.Value, guard.Token);
        var cname = await udp.ReceiveAsync(guard.Token);
        cname.Buffer[2] |= 0x80;
        await udp.SendAsync(cname.Buffer, cname.RemoteEndPoint, guard.Token);
        var soa = await udp.ReceiveAsync(guard.Token);
        byte[] negative = Response(soa.Buffer, new byte[22], 6);
        negative[7] = 0;
        negative[9] = 1;
        negative[soa.Buffer.Length + 1] = (byte)(12 + "_acme-challenge".Length + 1);
        await udp.SendAsync(negative, soa.RemoteEndPoint, guard.Token);
        var parent = await udp.ReceiveAsync(guard.Token);
        Assert.Equal(6, BinaryPrimitives.ReadUInt16BigEndian(parent.Buffer.AsSpan(parent.Buffer.Length - 4)));
        Assert.Equal("example", Encoding.ASCII.GetString(parent.Buffer, 13, parent.Buffer[12]));
        guard.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    [Theory]
    [InlineData(7, true)]  // Answer
    [InlineData(9, false)] // Authority
    [InlineData(11, false)] // Additional
    public async Task OnlyAnswerSectionSuppliesAliasEvidence(int countByte, bool inAnswer)
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var exchange = Wire.SendAsync((IPEndPoint)udp.Client.LocalEndPoint!, Fixture.Owner,
            DnsRecordType.SOA, true, DnsTransport.Udp, 2000, guard.Token);
        var request = await udp.ReceiveAsync(guard.Token);
        byte[] packet = Response(request.Buffer, new byte[] { 1, (byte)'a', 0 }, (int)DnsRecordType.CNAME);
        packet[7] = 0;
        packet[countByte] = 1;
        await udp.SendAsync(packet, request.RemoteEndPoint, guard.Token);
        var reply = await exchange;
        Assert.Equal(1, reply.Count);
        if (inAnswer) Assert.True(Assert.Single(reply.Answers).Is(Fixture.Owner, DnsRecordType.CNAME));
        else Assert.Empty(reply.Answers);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CallerCancellationClosesStalledTcpConnection(bool body)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var caller = new CancellationTokenSource();
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var checker = new DnsReadinessChecker(new DnsReadinessOptions((IPEndPoint)listener.LocalEndpoint), new DirectTcp(), new Clock(), () => { });
        var run = checker.WaitAsync(Fixture.Owner, Fixture.Value, caller.Token);
        using var peer = await listener.AcceptTcpClientAsync(guard.Token);
        var stream = peer.GetStream();
        await ReadFrame(stream, guard.Token);
        await stream.WriteAsync(body ? new byte[] { 0, 100, 1, 2 } : new byte[] { 0 }, guard.Token);
        var time = Stopwatch.StartNew(); caller.Cancel();
        Assert.Equal(caller.Token, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run)).CancellationToken);
        Assert.True(time.ElapsedMilliseconds < 500, $"Cancellation took {time.ElapsedMilliseconds} ms");
        await AssertClosed(stream, guard.Token);
    }

    [Fact]
    public async Task CallerCancellationStopsStalledUdpAndRejectsWrongPeer()
    {
        using var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var other = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var caller = new CancellationTokenSource();
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var checker = new DnsReadinessChecker(new DnsReadinessOptions((IPEndPoint)socket.Client.LocalEndPoint!));
        var run = checker.WaitAsync(Fixture.Owner, Fixture.Value, caller.Token);
        var request = await socket.ReceiveAsync(guard.Token);
        await other.SendAsync(Response(request.Buffer, Array.Empty<byte>()), request.RemoteEndPoint, guard.Token);
        await Task.Delay(25, guard.Token);
        Assert.False(socket.Available > 0);
        var time = Stopwatch.StartNew(); caller.Cancel();
        Assert.Equal(caller.Token, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run)).CancellationToken);
        Assert.True(time.ElapsedMilliseconds < 500);
    }

    [Fact]
    public async Task TcpReadsOneMaximumFrameAndClosesWithAnotherFrameAvailable()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var run = Wire.SendAsync((IPEndPoint)listener.LocalEndpoint!, Fixture.Owner, DnsRecordType.TXT, false, DnsTransport.Tcp, 2500, guard.Token);
        using var peer = await listener.AcceptTcpClientAsync(guard.Token);
        var stream = peer.GetStream();
        var req = await ReadFrame(stream, guard.Token);
        var packet = Response(req, new byte[65535 - req.Length - 12], 10);
        Assert.Equal(65535, packet.Length);
        var second = Response(req, new byte[] { 1, 65 });
        using var output = new MemoryStream();
        output.Write(new byte[] { 255, 255 }); output.Write(packet);
        for (int i = 0; i < 2; i++) { output.Write(new byte[] { 0, (byte)second.Length }); output.Write(second); }
        var frames = output.ToArray();
        using var trace = Environment.GetEnvironmentVariable("DNSREADINESS_ALLOCATION_TRACE") == "1" ? new AllocationTrace() : null;
        long before = GC.GetTotalAllocatedBytes(true);
        await stream.WriteAsync(frames, guard.Token);
        var reply = await run;
        this.output.WriteLine($"Managed process allocation during the 65535-byte response: {GC.GetTotalAllocatedBytes(true) - before:N0} bytes");
        if (trace != null)
        {
            await Task.Delay(150, guard.Token);
            this.output.WriteLine("Sampled managed allocations: " + trace.Summary);
        }
        Assert.Single(reply.Answers);
        Assert.DoesNotContain(reply.Answers, a => a.Type == DnsRecordType.TXT);
        await AssertClosed(stream, guard.Token);
    }
    private static async Task AssertClosed(NetworkStream stream, CancellationToken token)
    {
        try { Assert.Equal(0, await stream.ReadAsync(new byte[1], token)); }
        catch (IOException ex) when (ex.InnerException is SocketException se && se.SocketErrorCode == SocketError.ConnectionReset) { }
    }

    [Fact]
    public async Task CallerCanCancelAPendingTcpConnect()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start(1);
        var endpoint = (IPEndPoint)listener.LocalEndpoint;
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var held = new List<TcpClient>();
        try
        {
            // Hold this fixture's accept queue while observing one pending connect.
            bool pending = false;
            for (int i = 0; i < 8 && !pending; i++)
            {
                var peer = new TcpClient(AddressFamily.InterNetwork);
                held.Add(peer);
                using var probe = CancellationTokenSource.CreateLinkedTokenSource(guard.Token);
                probe.CancelAfter(150);
                try { await peer.ConnectAsync(endpoint, probe.Token); }
                catch (OperationCanceledException) when (!guard.IsCancellationRequested) { pending = true; }
            }
            Assert.True(pending, "The local listener did not provide a stalled connection.");
            using var caller = new CancellationTokenSource();
            var checker = new DnsReadinessChecker(new DnsReadinessOptions(endpoint), new DirectTcp(), new Clock(), () => { });
            var wait = checker.WaitAsync(Fixture.Owner, Fixture.Value, caller.Token);
            await Task.Delay(50, guard.Token);
            Assert.False(wait.IsCompleted);
            var elapsed = Stopwatch.StartNew();
            caller.Cancel();
            Assert.Equal(caller.Token, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait)).CancellationToken);
            Assert.True(elapsed.ElapsedMilliseconds < 500);
        }
        finally { foreach (var peer in held) peer.Dispose(); }
    }

    private sealed class DirectTcp : IDnsWire
    {
        public Task<Reply> SendAsync(IPEndPoint endpoint, string owner, DnsRecordType type, bool recursive, DnsTransport transport, int ms, CancellationToken token) =>
            Wire.SendAsync(endpoint, owner, type, recursive, DnsTransport.Tcp, ms, token);
    }

    private static async Task<byte[]> ReadFrame(NetworkStream stream, CancellationToken ct)
    {
        var size = new byte[2]; await stream.ReadExactlyAsync(size, ct);
        var data = new byte[BinaryPrimitives.ReadUInt16BigEndian(size)]; await stream.ReadExactlyAsync(data, ct); return data;
    }

    private static byte[] Response(byte[] query, byte[] rdata, int type = 16)
    {
        var packet = new byte[query.Length + 12 + rdata.Length]; query.CopyTo(packet, 0);
        packet[2] = 0x84; packet[3] = 0; packet[7] = 1;
        var rr = packet.AsSpan(query.Length);
        rr[0] = 0xc0; rr[1] = 12;
        BinaryPrimitives.WriteUInt16BigEndian(rr[2..], (ushort)type);
        BinaryPrimitives.WriteUInt16BigEndian(rr[4..], 1);
        BinaryPrimitives.WriteUInt16BigEndian(rr[10..], (ushort)rdata.Length);
        rdata.CopyTo(rr[12..]); return packet;
    }
}
