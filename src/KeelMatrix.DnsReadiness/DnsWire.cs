using System.Net;
using DnsClientX;

namespace KeelMatrix.DnsReadiness;

internal interface IDnsWire
{
    Task<Reply> SendAsync(IPEndPoint endpoint, string owner, DnsRecordType type, bool recursive,
        DnsTransport transport, int timeoutMilliseconds, CancellationToken token);
}

internal sealed class Record
{
    internal Record(string owner, DnsRecordType type, ushort? @class, string value, byte[]? bytes = null)
    {
        Owner = owner;
        Type = type;
        Class = @class;
        Value = value;
        Bytes = bytes;
    }

    internal string Owner { get; }
    internal DnsRecordType Type { get; }
    internal ushort? Class { get; }
    internal string Value { get; }
    internal byte[]? Bytes { get; }

    internal bool Is(string name, DnsRecordType type) =>
        Type == type && Class == 1 && string.Equals(Owner, name, StringComparison.OrdinalIgnoreCase);
}

internal sealed class Reply
{
    internal int Code { get; set; }
    internal bool Authoritative { get; set; }
    internal bool Truncated { get; set; }
    internal int Count { get; set; }
    internal IReadOnlyList<Record> Answers { get; set; } = Array.Empty<Record>();
}

internal sealed class DnsWire : IDnsWire
{
    public async Task<Reply> SendAsync(IPEndPoint endpoint, string owner, DnsRecordType type, bool recursive,
        DnsTransport transport, int timeoutMilliseconds, CancellationToken token)
    {
        var query = new DnsMessage(owner, type, new DnsMessageOptions(false, false, RecursionDesired: recursive, QueryClass: 1));
        string address = endpoint.Address.ToString();
        var result = transport == DnsTransport.Udp
            ? await DnsWireQueryClient.QueryUdpAsync(address, endpoint.Port, query, timeoutMilliseconds, false, token).ConfigureAwait(false)
            : await DnsWireQueryClient.QueryTcpAsync(address, endpoint.Port, query, timeoutMilliseconds, token).ConfigureAwait(false);
        var response = result.Response;
        // Count header records including pseudo-records before projecting answers.
        byte[] packet = result.ResponseMessage;
        int count = (packet[6] + packet[8] + packet[10]) * 256 + packet[7] + packet[9] + packet[11];
        return new Reply
        {
            Count = count,
            Code = (int)response.Status,
            Authoritative = response.IsAuthoritativeAnswer,
            Truncated = response.IsTruncated,
            Answers = count > 512 ? Array.Empty<Record>() : response.Answers.Select(a =>
                new Record(a.OriginalName, a.Type, a.Class, a.DataRaw,
                    a.Type is DnsRecordType.TXT or DnsRecordType.A or DnsRecordType.AAAA ? a.RawRdata : null)).ToArray()
        };
    }
}
