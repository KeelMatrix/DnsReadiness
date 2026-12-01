using System.Net;
using System.Net.Sockets;

namespace KeelMatrix.DnsReadiness;

internal static class Destinations
{
    private static readonly (byte[] Network, int Bits)[] Denied = Networks(
        "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16",
        "172.16.0.0/12", "192.0.0.0/24", "192.0.2.0/24", "192.88.99.0/24", "192.168.0.0/16",
        "198.18.0.0/15", "198.51.100.0/24", "203.0.113.0/24", "224.0.0.0/4", "240.0.0.0/4",
        "2001::/23", "2001:db8::/32", "2002::/16", "3fff::/20");

    internal static IPAddress Copy(IPAddress address)
    {
        if (address == null) throw new ArgumentNullException(nameof(address));
        if (address.AddressFamily == AddressFamily.InterNetworkV6 && address.ScopeId != 0)
            throw new ArgumentException("Scoped IPv6 is unsupported.", nameof(address));
        return address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : new IPAddress(address.GetAddressBytes());
    }

    internal static bool CanBeEndpoint(IPAddress address)
    {
        byte[] bytes = address.GetAddressBytes();
        if (bytes.Length == 4) return !address.Equals(IPAddress.Any) && (bytes[0] & 0xf0) != 0xe0 && !address.Equals(IPAddress.Broadcast);
        return address.ScopeId == 0 && !address.Equals(IPAddress.IPv6Any) && !address.IsIPv6Multicast;
    }

    internal static bool Public(IPAddress ip)
    {
        byte[] bytes = ip.GetAddressBytes();
        if (bytes.Length == 16 && (bytes[0] & 0xe0) != 0x20) return false;
        return !Denied.Any(prefix => Contains(prefix.Network, prefix.Bits, bytes));
    }

    private static (byte[], int)[] Networks(params string[] values) => values.Select(value =>
    {
        var parts = value.Split('/');
        return (IPAddress.Parse(parts[0]).GetAddressBytes(), int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture));
    }).ToArray();

    private static bool Contains(byte[] network, int bits, byte[] address)
    {
        if (network.Length != address.Length) return false;
        int whole = bits / 8;
        for (int i = 0; i < whole; i++) if (network[i] != address[i]) return false;
        int mask = 0xff << (8 - bits % 8);
        return bits % 8 == 0 || ((network[whole] ^ address[whole]) & mask) == 0;
    }

    internal static int Compare(IPAddress left, IPAddress right)
    {
        byte[] a = left.GetAddressBytes(), b = right.GetAddressBytes();
        if (a.Length != b.Length) return a.Length.CompareTo(b.Length);
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return a[i].CompareTo(b[i]);
        return 0;
    }
}
