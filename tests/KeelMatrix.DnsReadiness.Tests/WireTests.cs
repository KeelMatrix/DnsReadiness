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
        await stream.WriteAsync(output.ToArray(), guard.Token);
        var reply = await run;
        Assert.Single(reply.Answers);
        Assert.DoesNotContain(reply.Answers, a => a.Type == DnsRecordType.TXT);
        await AssertClosed(stream, guard.Token);
    }
    private static async Task AssertClosed(NetworkStream stream, CancellationToken token)
    {
        try { Assert.Equal(0, await stream.ReadAsync(new byte[1], token)); }
        catch (IOException ex) when (ex.InnerException is SocketException se && se.SocketErrorCode == SocketError.ConnectionReset) { }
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
